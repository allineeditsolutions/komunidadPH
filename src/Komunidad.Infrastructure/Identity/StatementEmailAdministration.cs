using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class BillingRateAdministration
{
    public async Task<(IReadOnlyList<StatementEmailRecipient> Recipients, int PreviouslyAttempted, int AwaitingVerifiedEmail, int Remaining)>
        ClaimStatementEmailsAsync(Guid runId, CancellationToken ct)
    {
        const int batchSize = 4;
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.BillingRunsPost, ct);
        var run = await database.BillingRuns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == runId, ct)
            ?? throw new AdministrationException("billing.run_not_found", AdministrationError.NotFound);
        var now = clock.GetUtcNow();
        var recipients = await EligibleStatementRecipientsAsync(run, now, ct);
        var existing = database.StatementEmailAttempts.Where(x => x.RunId == runId);
        var waiting = recipients.Where(id => !existing.Any(attempt => attempt.RecipientId == id));
        var available = database.BillingContacts.AsNoTracking().Where(contact => contact.VerifiedEmail != null && waiting.Contains(contact.UserId));
        var waitingCount = await waiting.CountAsync(ct);
        var availableCount = await available.CountAsync(ct);
        var attemptedCount = await existing.CountAsync(ct);
        var claimed = await available.OrderBy(contact => contact.UserId).Take(batchSize)
            .Select(contact => new StatementEmailRecipient(contact.UserId, contact.VerifiedEmail!)).ToListAsync(ct);
        database.StatementEmailAttempts.AddRange(claimed.Select(contact =>
            new StatementEmailAttempt(run.TenantId, runId, contact.UserId, actor.UserId!.Value, now)));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (claimed, attemptedCount, waitingCount - availableCount, availableCount - claimed.Count);
    }

    private async Task<IQueryable<Guid>> EligibleStatementRecipientsAsync(BillingRun run, DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var allowed = await settingsResolver.GrantingRolesAsync([AssociationRole.Owner, AssociationRole.Resident],
            RolePermissions.UnitRead, now, ct);
        var recipients = from delivery in database.StatementDeliveries.AsNoTracking()
                         join unit in database.Units.AsNoTracking() on new { delivery.TenantId, Id = delivery.UnitId }
                             equals new { unit.TenantId, unit.Id }
                         join grant in database.UnitGrants.AsNoTracking() on new { delivery.TenantId, Id = delivery.GrantId }
                             equals new { grant.TenantId, grant.Id }
                         join member in database.Memberships.AsNoTracking()
                             on new { grant.TenantId, grant.UserId, grant.Role } equals new { member.TenantId, member.UserId, member.Role }
                         where delivery.RunId == run.Id && delivery.DeliveredAt <= now &&
                             delivery.RecipientId == grant.UserId && allowed.Contains(grant.Role) &&
                             grant.RevokedAt == null && grant.StartsAt <= now && (grant.EndsAt == null || grant.EndsAt > now) &&
                             !member.IsRevoked && member.StartsAt <= now && (member.EndsAt == null || member.EndsAt > now)
                         join occupancy in database.UnitOccupancies.AsNoTracking().Where(term => term.Relation == OccupancyRelation.Tenant &&
                             term.StartsOn <= today && term.EndsOn > today)
                             on new { unit.TenantId, UnitId = unit.Id, unit.BillToOccupancyId }
                             equals new { occupancy.TenantId, occupancy.UnitId, BillToOccupancyId = (Guid?)occupancy.Id } into terms
                         from term in terms.DefaultIfEmpty()
                         where delivery.OccupancyId == null
                             ? term == null && grant.Role == AssociationRole.Owner
                             : term != null && term.Id == delivery.OccupancyId && term.ResidentGrantId == grant.Id &&
                                 term.StartsOn <= run.DueOn && term.EndsOn > run.DueOn && grant.Role == AssociationRole.Resident
                         select delivery.RecipientId;
        return recipients.Distinct();
    }

    public async Task CompleteStatementEmailsAsync(Guid runId, IReadOnlyDictionary<Guid, bool> outcomes, CancellationToken ct)
    {
        if (outcomes.Count == 0) { return; }
        var ids = outcomes.Keys.ToArray();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var attempts = await database.StatementEmailAttempts.Where(attempt =>
            attempt.RunId == runId && attempt.RequestedBy == actor.UserId && ids.Contains(attempt.RecipientId)).ToListAsync(ct);
        foreach (var attempt in attempts)
        {
            attempt.Complete(outcomes[attempt.RecipientId]);
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

public sealed record StatementEmailRecipient(Guid UserId, string EncryptedEmail);
