using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class PrivacyRequestAdministration
{
    public async Task<(string Status, string? ProtectedEmail)> ClaimPrivacyEmailAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var reviewer = await RequireAsync(review: true, now, ct);
        var request = await database.PrivacyRequests.Where(x => x.Id == id)
            .Select(x => new { x.TenantId, x.RequestedBy, x.ClosedAt, x.NotifyByEmail }).SingleOrDefaultAsync(ct)
            ?? throw new AdministrationException("privacy_request.not_found", AdministrationError.NotFound);
        if (request.RequestedBy == reviewer) { throw Denied(); }
        if (request.ClosedAt is null || !request.NotifyByEmail) { return ("NotRequested", null); }
        var existing = await database.PrivacyRequestEmailAttempts.AsNoTracking().SingleOrDefaultAsync(x => x.RequestId == id, ct);
        if (existing is not null) { return (EmailStatus(existing.Submitted), null); }

        if (!(await AdministrationGuard.ActiveRolesAsync(database, request.RequestedBy, now, ct))
            .Any(role => RolePermissions.Grants(role, RolePermissions.PrivacyRequestsSelf))) { return ("NotEligible", null); }
        var email = await database.BillingContacts.Where(x => x.UserId == request.RequestedBy)
            .Select(x => x.VerifiedEmail).SingleOrDefaultAsync(ct);
        if (email is null) { return ("NoVerifiedEmail", null); }
        database.PrivacyRequestEmailAttempts.Add(new PrivacyRequestEmailAttempt(request.TenantId, id, reviewer, now));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ("Claimed", email);
    }

    public async Task CompletePrivacyEmailAsync(Guid id, bool submitted, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var attempt = await database.PrivacyRequestEmailAttempts.SingleAsync(x => x.RequestId == id && x.RequestedBy == actor.UserId, ct);
        attempt.Complete(submitted);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static string EmailStatus(bool? submitted) => submitted switch
    {
        true => "Submitted",
        false => "Unconfirmed",
        null => "Attempted"
    };
}
