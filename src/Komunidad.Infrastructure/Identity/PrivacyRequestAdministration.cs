using System.Data;
using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class PrivacyRequestAdministration(KomunidadDbContext database, AdministrationActor actor,
    TimeProvider clock, IDataProtectionProvider protection)
{
    public async Task<PrivacyRequestPage> ListAsync(bool review, bool openOnly, long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var user = await RequireAsync(review, clock.GetUtcNow(), ct);
        const int limit = 20;
        var rows = await database.PrivacyRequests.AsNoTracking().Where(x => (review || x.RequestedBy == user) &&
                (!openOnly || x.ClosedAt == null) && (before == null || x.Sequence < before))
            .OrderByDescending(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        var requestIds = rows.Take(limit).Where(x => x.ClosedAt != null && x.NotifyByEmail).Select(x => x.Id).ToArray();
        var attempts = review && requestIds.Length > 0 ? await database.PrivacyRequestEmailAttempts.AsNoTracking()
            .Where(x => requestIds.Contains(x.RequestId)).ToDictionaryAsync(x => x.RequestId, x => x.Submitted, ct) : [];
        var items = rows.Take(limit).Select(x => new PrivacyRequestItem(x.Id, review ? x.RequestedBy : null, x.Kind,
            Unprotect(x.Id, "request", x.ProtectedDetails), x.RequestedAt, x.ClosedAt, x.Outcome,
            x.ProtectedResponse is null ? null : Unprotect(x.Id, "response", x.ProtectedResponse), ExportDeadline(x), x.NotifyByEmail,
            review && x.ClosedAt != null && x.NotifyByEmail
                ? attempts.TryGetValue(x.Id, out var submission) ? EmailStatus(submission) : "NotAttempted"
                : null)).ToList();
        return new PrivacyRequestPage(items, rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task SubmitAsync(SubmitPrivacyRequest request, CancellationToken ct)
    {
        var details = ValidateText(request.Details);
        if (request.Id == Guid.Empty || request.Kind is not ("Access" or "Correction" or "Export")) { throw Invalid(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireAsync(review: false, now, ct);
        // Identifiers are scoped to the requester in the API so a retry cannot disclose another request.
        var existing = await database.PrivacyRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id && x.RequestedBy == user, ct);
        if (existing is not null)
        {
            if (existing.Kind == request.Kind && existing.NotifyByEmail == request.NotifyByEmail &&
                Unprotect(existing.Id, "request", existing.ProtectedDetails) == details) { return; }
            throw Conflict();
        }
        database.PrivacyRequests.Add(new PrivacyRequest(database.CurrentTenantId!.Value, request.Id, user, request.Kind,
            Protector(request.Id, "request").Protect(details), now, request.NotifyByEmail));
        try
        {
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            throw Conflict();
        }
    }

    public async Task<bool> CloseAsync(Guid id, ClosePrivacyRequest request, CancellationToken ct)
    {
        var response = ValidateText(request.Response);
        if (request.Outcome is not ("Resolved" or "Declined")) { throw Invalid(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireAsync(review: true, now, ct);
        var item = await database.PrivacyRequests.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AdministrationException("privacy_request.not_found", AdministrationError.NotFound);
        if (item.RequestedBy == user) { throw Denied(); }
        if (request.ApproveExport && (item.Kind != "Export" || request.Outcome != "Resolved")) { throw Invalid(); }
        if (item.ClosedAt is not null)
        {
            if (item.ClosedBy == user && item.Outcome == request.Outcome && item.ExportApproved == request.ApproveExport &&
                Unprotect(item.Id, "response", item.ProtectedResponse!) == response) { return item.NotifyByEmail; }
            throw Conflict();
        }
        item.Close(user, now, request.Outcome, Protector(id, "response").Protect(response), request.ApproveExport);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return item.NotifyByEmail;
    }

    private async Task<Guid> RequireAsync(bool review, DateTimeOffset now, CancellationToken ct)
        => (await RequireAccessAsync(review, now, ct)).User;

    private async Task<(Guid User, List<AssociationRole> Roles)> RequireAccessAsync(bool review, DateTimeOffset now, CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        var permission = review ? RolePermissions.PrivacyRequestsReview : RolePermissions.PrivacyRequestsSelf;
        if ((!actor.CompletedMfa && (review || roles.Any(RolePermissions.RequiresMfa))) ||
            !roles.Any(role => RolePermissions.Grants(role, permission))) { throw Denied(); }
        return (user, roles);
    }

    private IDataProtector Protector(Guid id, string purpose) => protection.CreateProtector("KomunidadPH.PrivacyRequest.v1")
        .CreateProtector(database.CurrentTenantId!.Value.ToString("D")).CreateProtector(id.ToString("D")).CreateProtector(purpose);

    private string Unprotect(Guid id, string purpose, string value)
    {
        try { return Protector(id, purpose).Unprotect(value); }
        catch (CryptographicException) { throw new AdministrationException("privacy_request.unavailable", AdministrationError.Unavailable); }
    }

    private static string ValidateText(string? value)
    {
        var text = value?.ReplaceLineEndings("\n").Trim();
        if (text is not { Length: > 0 and <= 2000 } || text.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\t'))) { throw Invalid(); }
        return text;
    }

    private static AdministrationException Invalid() => new("privacy_request.invalid");
    private static AdministrationException Conflict() => new("privacy_request.conflict", AdministrationError.Conflict);
    private static AdministrationException Denied() => new("privacy_request.access_denied", AdministrationError.Forbidden);
}
