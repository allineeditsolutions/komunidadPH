using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<(bool Emergency, IReadOnlyList<AnnouncementEmailRecipient> Recipients, AnnouncementEmailReceipt Receipt)>
        PrepareAnnouncementEmailAsync(Guid id, bool send, CancellationToken ct)
    {
        const int batchSize = 4;
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var publisher = await RequireAnnouncementPublisherAsync(now, ct);
        var notice = await ReadPublishedAnnouncementForDeliveryAsync(id, ct);
        var attempts = database.AnnouncementEmailAttempts.AsNoTracking().Where(attempt => attempt.AnnouncementId == id);
        var waiting = AnnouncementAccess.EligibleRecipients(database, now).Where(user => !attempts.Any(attempt => attempt.RecipientId == user));
        var available = database.BillingContacts.AsNoTracking().Where(contact =>
            contact.VerifiedEmail != null && waiting.Contains(contact.UserId));
        var waitingCount = await waiting.CountAsync(ct);
        var availableCount = await available.CountAsync(ct);
        var totals = await attempts.GroupBy(attempt => attempt.Submitted)
            .Select(group => new { Submitted = group.Key, Count = group.Count() }).ToListAsync(ct);

        List<AnnouncementEmailRecipient> recipients = [];
        if (send)
        {
            recipients = await available.OrderBy(contact => contact.UserId).Take(batchSize)
                .Select(contact => new AnnouncementEmailRecipient(contact.UserId, contact.VerifiedEmail!)).ToListAsync(ct);
            database.AnnouncementEmailAttempts.AddRange(recipients.Select(contact =>
                new AnnouncementEmailAttempt(notice.TenantId, id, contact.UserId, publisher, now)));
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return (notice.Emergency, recipients, new AnnouncementEmailReceipt(
            totals.SingleOrDefault(total => total.Submitted == true)?.Count ?? 0,
            totals.SingleOrDefault(total => total.Submitted == false)?.Count ?? 0,
            totals.SingleOrDefault(total => total.Submitted == null)?.Count ?? 0,
            waitingCount - availableCount, availableCount - recipients.Count));
    }

    private async Task<Announcement> ReadPublishedAnnouncementForDeliveryAsync(Guid id, CancellationToken ct)
    {
        var notice = await database.Announcements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AdministrationException("announcement.not_found", AdministrationError.NotFound);
        if (notice.WithdrawnAt is not null) { throw new AdministrationException("announcement.withdrawn", AdministrationError.Conflict); }
        return notice;
    }

    public async Task CompleteAnnouncementEmailAsync(Guid id, IReadOnlyDictionary<Guid, bool> outcomes, CancellationToken ct)
    {
        if (outcomes.Count == 0) { return; }
        var recipients = outcomes.Keys.ToArray();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var attempts = await database.AnnouncementEmailAttempts.Where(attempt => attempt.AnnouncementId == id &&
            attempt.RequestedBy == actor.UserId && attempt.Submitted == null && recipients.Contains(attempt.RecipientId)).ToListAsync(ct);
        foreach (var attempt in attempts)
        {
            attempt.Complete(outcomes[attempt.RecipientId]);
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

public sealed record AnnouncementEmailRecipient(Guid UserId, string EncryptedEmail);
