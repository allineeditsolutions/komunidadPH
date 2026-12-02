using System.Data;
using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<TransparencyDocumentPage> ListTransparencyDocumentsAsync(long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        const int pageSize = 30;
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireTransparencyReadAsync(clock.GetUtcNow(), ct);
        var rows = await database.TransparencyDocuments.AsNoTracking()
            .Where(x => x.WithdrawnAt == null && (before == null || x.Sequence < before))
            .OrderByDescending(x => x.Sequence).Take(pageSize + 1)
            .Select(x => new { x.Sequence, Document = new TransparencyDocumentItem(x.Id, x.Title, x.Category, x.PublishedAt) })
            .ToListAsync(ct);
        return new TransparencyDocumentPage(rows.Take(pageSize).Select(x => x.Document).ToList(),
            rows.Count > pageSize ? rows[pageSize - 1].Sequence : null);
    }

    public async Task<byte[]> DownloadTransparencyDocumentAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireTransparencyReadAsync(clock.GetUtcNow(), ct);
        return await database.TransparencyDocuments.AsNoTracking().Where(x => x.Id == id && x.WithdrawnAt == null)
            .Select(x => x.Pdf).SingleOrDefaultAsync(ct)
            ?? throw new AdministrationException("transparency.document_not_found", AdministrationError.NotFound);
    }

    public async Task PublishTransparencyDocumentAsync(PublishTransparencyDocument request, CancellationToken ct)
    {
        var title = request.Title?.Trim();
        if (request.Id == Guid.Empty || !request.Confirmed || title is not { Length: > 0 and <= 160 } ||
            title.Any(char.IsControl) || request.Category is not ("FinancialStatement" or "Budget" or "Bylaws" or "Other"))
        {
            throw new AdministrationException("transparency.invalid_document");
        }
        var pdf = request.Pdf;
        if (pdf is not { Length: >= 12 and <= SettingResolution.MaxBytes } ||
            !pdf.AsSpan().StartsWith("%PDF-"u8) || pdf.AsSpan(Math.Max(0, pdf.Length - 1024)).LastIndexOf("%%EOF"u8) < 0)
        {
            throw new AdministrationException("transparency.invalid_pdf");
        }
        var digest = Convert.ToHexStringLower(SHA256.HashData(pdf));
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireTransparencyPublisherAsync(now, ct);
        var existing = await database.TransparencyDocuments.AsNoTracking().Where(x => x.Id == request.Id)
            .Select(x => new { x.PublishedBy, x.WithdrawnAt, x.Title, x.Category, x.Sha256 }).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (existing.PublishedBy == user && existing.WithdrawnAt is null && existing.Title == title &&
                existing.Category == request.Category && existing.Sha256 == digest) { return; }
            throw new AdministrationException("transparency.publication_conflict", AdministrationError.Conflict);
        }
        database.TransparencyDocuments.Add(new TransparencyDocument(database.CurrentTenantId!.Value, request.Id, title,
            request.Category, pdf, digest, user, now));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task WithdrawTransparencyDocumentAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireTransparencyPublisherAsync(now, ct);
        var document = await database.TransparencyDocuments.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AdministrationException("transparency.document_not_found", AdministrationError.NotFound);
        if (document.WithdrawnAt is not null) { return; }
        document.Withdraw(user, now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task RequireTransparencyReadAsync(DateTimeOffset now, CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if ((!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) ||
            !await TransparencyAccess.CanReadAsync(database, roles, user, now, ct)) { throw Denied(); }
    }

    private async Task<Guid> RequireTransparencyPublisherAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.TransparencyPublish))) { throw Denied(); }
        return user;
    }
}
