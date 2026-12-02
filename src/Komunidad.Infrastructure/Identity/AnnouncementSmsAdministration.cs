using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<(bool Emergency, IReadOnlyList<SmsRecipient> Recipients, AnnouncementSmsReceipt Receipt)>
        PrepareAnnouncementSmsAsync(Guid id, bool send, CancellationToken ct)
    {
        const int batchSize = 4;
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var publisher = await RequireAnnouncementPublisherAsync(now, ct);
        var notice = await ReadPublishedAnnouncementForDeliveryAsync(id, ct);
        var attempts = database.AnnouncementSmsAttempts.AsNoTracking().Where(attempt => attempt.AnnouncementId == id);
        var ready = AnnouncementSmsTargets(id, now).Where(contact => !attempts.Any(attempt => attempt.RecipientId == contact.UserId));
        var readyCount = await ready.CountAsync(ct);
        var totals = await attempts.GroupBy(attempt => attempt.Outcome)
            .Select(group => new { Outcome = group.Key, Count = group.Count() }).ToListAsync(ct);
        List<SmsRecipient> recipients = [];
        if (send)
        {
            recipients = await ready.OrderBy(contact => contact.UserId).Take(batchSize).ToListAsync(ct);
            database.AnnouncementSmsAttempts.AddRange(recipients.Select(contact =>
                new AnnouncementSmsAttempt(notice.TenantId, id, contact.UserId, publisher, now)));
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        int Count(string? outcome) => totals.SingleOrDefault(total => total.Outcome == outcome)?.Count ?? 0;
        return (notice.Emergency, recipients, new AnnouncementSmsReceipt(
            Count("Submitted"), Count("Unconfirmed"), Count("Skipped"), Count(null), readyCount - recipients.Count));
    }

    public async Task<IReadOnlyDictionary<Guid, string>> RecheckAnnouncementSmsAsync(Guid id, Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) { return new Dictionary<Guid, string>(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        await RequireAnnouncementPublisherAsync(now, ct);
        return await AnnouncementSmsTargets(id, now).Where(contact => ids.Contains(contact.UserId) &&
                database.AnnouncementSmsAttempts.Any(attempt => attempt.AnnouncementId == id && attempt.RecipientId == contact.UserId &&
                    attempt.RequestedBy == actor.UserId && attempt.Outcome == null))
            .ToDictionaryAsync(contact => contact.UserId, contact => contact.EncryptedNumber, ct);
    }

    public async Task CompleteAnnouncementSmsAsync(Guid id, IReadOnlyDictionary<Guid, bool?> outcomes, CancellationToken ct)
    {
        if (outcomes.Count == 0) { return; }
        var ids = outcomes.Keys.ToArray();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var attempts = await database.AnnouncementSmsAttempts.Where(attempt => attempt.AnnouncementId == id &&
            attempt.RequestedBy == actor.UserId && attempt.Outcome == null && ids.Contains(attempt.RecipientId)).ToListAsync(ct);
        foreach (var attempt in attempts) { attempt.Complete(outcomes[attempt.RecipientId]); }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private IQueryable<SmsRecipient> AnnouncementSmsTargets(Guid id, DateTimeOffset now)
    {
        var eligible = AnnouncementAccess.EligibleRecipients(database, now);
        return database.Database.SqlQuery<SmsRecipient>($"""
            SELECT recipient_id AS "UserId", verified_number AS "EncryptedNumber"
            FROM komunidad.announcement_sms_targets({id}, {now})
            """).Where(contact => eligible.Contains(contact.UserId));
    }
}
