using System.Data;
using System.Text.Json;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class VendorAdministration(KomunidadDbContext database, AdministrationActor actor, TimeProvider clock)
{
    public async Task<VendorPage> ListAsync(long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireAsync(RolePermissions.VendorsRead, ct);
        const int limit = 20;
        var rows = await database.ServiceVendors.AsNoTracking().Where(x => before == null || x.Sequence < before)
            .OrderByDescending(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        var ids = rows.Take(limit).Select(x => x.Id).ToArray();
        var counts = ids.Length == 0 ? [] : await database.Database.SqlQuery<VendorJobCount>($"""
            SELECT * FROM komunidad.vendor_completed_jobs({ids})
            """).ToListAsync(ct);
        var jobs = counts.ToDictionary(x => x.Id, x => x.Jobs);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8)).DateTime);
        var items = rows.Take(limit).Select(row =>
        {
            var documents = ReadDocuments(row).Select(document => new VendorDocumentItem(document.Name!, document.Required,
                document.Verified, document.ExpiresOn, DocumentStatus(document, today))).ToList();
            var eligible = row.Active && documents.Where(document => document.Required)
                .All(document => document.Status is "Current" or "Expiring");
            return new VendorItem(row.Id, row.Name, row.Service, row.Rating, row.Active, eligible,
                jobs.GetValueOrDefault(row.Id), row.Revision, documents);
        }).ToList();
        return new VendorPage(items, rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task SaveAsync(SaveVendorRequest request, bool create, CancellationToken ct)
    {
        var name = CleanLabel(request.Name, 160);
        var service = CleanLabel(request.Service, 120);
        if (request.Id == Guid.Empty || request.Revision < 0 || (create && request.Revision != 0) ||
            (request.Rating is { } rating && (rating is < 1 or > 5 || decimal.Round(rating, 1) != rating)) ||
            request.Documents is not { Count: > 0 and <= 12 }) { throw Invalid(); }

        var documents = request.Documents.Select(document =>
        {
            if (document is null || (document.ExpiresOn is { } date && date.Year is < 1900 or > 9998)) { throw Invalid(); }
            return document with { Name = CleanLabel(document.Name, 120) };
        }).ToList();
        if (!documents.Any(document => document.Required) ||
            documents.Select(document => document.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != documents.Count)
        {
            throw Invalid();
        }
        var json = JsonSerializer.Serialize(documents, JsonSerializerOptions.Web);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.MaintenanceReview, ct);
        var existing = await database.ServiceVendors.SingleOrDefaultAsync(x => x.Id == request.Id, ct);
        if (existing is null)
        {
            if (!create) { throw new AdministrationException("vendor.not_found", AdministrationError.NotFound); }
            database.ServiceVendors.Add(new ServiceVendor(database.CurrentTenantId!.Value, request.Id, name, service,
                request.Rating, request.Active, json));
        }
        else
        {
            var matches = existing.Name == name && existing.Service == service && existing.Rating == request.Rating &&
                existing.Active == request.Active && ReadDocuments(existing).SequenceEqual(documents);
            if (matches && (existing.Revision == request.Revision || (!create && existing.Revision - 1 == request.Revision))) { return; }
            if (create || existing.Revision != request.Revision) { throw Conflict(); }
            existing.Update(name, service, request.Rating, request.Active, json);
        }
        try
        {
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { throw Conflict(); }
    }

    private async Task RequireAsync(string permission, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, clock.GetUtcNow(), ct))
                .Any(role => RolePermissions.Grants(role, permission)))
        {
            throw new AdministrationException("tenant.access_denied", AdministrationError.Forbidden);
        }
    }

    private static List<VendorDocument> ReadDocuments(ServiceVendor vendor)
        => JsonSerializer.Deserialize<List<VendorDocument>>(vendor.Documents, JsonSerializerOptions.Web)!;

    private static string DocumentStatus(VendorDocument document, DateOnly today)
    {
        if (!document.Verified) { return "Unverified"; }
        if (document.ExpiresOn < today) { return "Expired"; }
        if (document.ExpiresOn <= today.AddDays(30)) { return "Expiring"; }
        return "Current";
    }

    private static string CleanLabel(string? value, int maxLength)
    {
        var text = value?.Trim();
        if (text is not { Length: > 0 } || text.Length > maxLength || text.Any(char.IsControl)) { throw Invalid(); }
        return text;
    }

    private static AdministrationException Invalid() => new("vendor.invalid");
    private static AdministrationException Conflict() => new("vendor.conflict", AdministrationError.Conflict);
    private sealed record VendorJobCount(Guid Id, long Jobs);
}
