using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed record ComplianceReminderClaim(Guid DeadlineId, DateOnly DueOn, Guid RecipientId);

public sealed class ComplianceReminderAdministration(KomunidadDbContext database, TimeProvider clock)
{
    public async Task<IReadOnlyList<ComplianceReminderClaim>> ClaimAsync(CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var claims = await Eligible(now).Where(item => !database.ComplianceReminderAttempts.Any(attempt =>
                attempt.DeadlineId == item.DeadlineId && attempt.DueOn == item.DueOn && attempt.RecipientId == item.RecipientId))
            .OrderBy(item => item.DueOn).ThenBy(item => item.DeadlineId).ThenBy(item => item.RecipientId)
            .Take(8).Select(item => new ComplianceReminderClaim(item.DeadlineId, item.DueOn, item.RecipientId)).ToListAsync(ct);
        var tenant = database.CurrentTenantId!.Value;
        database.ComplianceReminderAttempts.AddRange(claims.Select(item =>
            new ComplianceReminderAttempt(tenant, item.DeadlineId, item.DueOn, item.RecipientId, now)));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return claims;
    }

    public async Task<string?> ReadRecipientAsync(ComplianceReminderClaim claim, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        return await Eligible(clock.GetUtcNow()).Where(item => item.DeadlineId == claim.DeadlineId &&
            item.DueOn == claim.DueOn && item.RecipientId == claim.RecipientId)
            .Select(item => item.EncryptedEmail).SingleOrDefaultAsync(ct);
    }

    public async Task CompleteAsync(ComplianceReminderClaim claim, bool submitted, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await database.ComplianceReminderAttempts.Where(x => x.DeadlineId == claim.DeadlineId && x.DueOn == claim.DueOn &&
            x.RecipientId == claim.RecipientId && x.Submitted == null).ExecuteUpdateAsync(
            update => update.SetProperty(x => x.Submitted, submitted), ct);
        await transaction.CommitAsync(ct);
    }

    private IQueryable<Recipient> Eligible(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        return from deadline in database.ComplianceDeadlines.AsNoTracking()
               where deadline.CompletedAt == null && deadline.ReminderRole != null && deadline.DueOn >= today &&
                   deadline.DueOn.AddDays(-deadline.ReminderDays) <= today
               join member in database.Memberships.AsNoTracking()
                   on new { deadline.TenantId, Role = deadline.ReminderRole } equals
                       new { member.TenantId, Role = (AssociationRole?)member.Role }
               where !member.IsRevoked && member.StartsAt <= now && (member.EndsAt == null || member.EndsAt > now)
               join contact in database.BillingContacts.AsNoTracking()
                   on new { member.TenantId, member.UserId } equals new { contact.TenantId, contact.UserId }
               where contact.VerifiedEmail != null
               select new Recipient
               {
                   DeadlineId = deadline.Id, DueOn = deadline.DueOn, RecipientId = member.UserId, EncryptedEmail = contact.VerifiedEmail!,
               };
    }

    private sealed class Recipient
    {
        public Guid DeadlineId { get; init; }
        public DateOnly DueOn { get; init; }
        public Guid RecipientId { get; init; }
        public string EncryptedEmail { get; init; } = "";
    }
}
