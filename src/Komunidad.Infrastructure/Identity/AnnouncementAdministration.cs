using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<AnnouncementPage> ListAnnouncementsAsync(long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        const int limit = 30;
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var user = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if ((!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) ||
            !await AnnouncementAccess.CanReadAsync(database, roles, user, now, ct)) { throw Denied(); }
        var rows = await database.Announcements.AsNoTracking().Where(x => x.WithdrawnAt == null &&
                (before == null || x.Sequence < before))
            .OrderByDescending(x => x.Sequence).Take(limit + 1)
            .Select(x => new { x.Sequence, Item = new AnnouncementItem(x.Id, x.Title, x.Body, x.Emergency, x.PublishedAt) })
            .ToListAsync(ct);
        return new AnnouncementPage(rows.Take(limit).Select(x => x.Item).ToList(), rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task PublishAnnouncementAsync(PublishAnnouncement request, CancellationToken ct)
    {
        var title = request.Title?.Trim();
        var body = request.Body?.ReplaceLineEndings("\n").Trim();
        if (request.Id == Guid.Empty || title is not { Length: > 0 and <= 120 } || title.Any(char.IsControl) ||
            body is not { Length: > 0 and <= 4000 } || body.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\t')) ||
            (request.Emergency && !request.EmergencyConfirmed))
        {
            throw new AdministrationException("announcement.invalid_notice");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireAnnouncementPublisherAsync(now, ct);
        var existing = await database.Announcements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, ct);
        if (existing is not null)
        {
            if (existing.PublishedBy == user && existing.WithdrawnAt is null && existing.Title == title &&
                existing.Body == body && existing.Emergency == request.Emergency) { return; }
            throw new AdministrationException("announcement.publication_conflict", AdministrationError.Conflict);
        }
        database.Announcements.Add(new Announcement(database.CurrentTenantId!.Value, request.Id, title, body, request.Emergency, user, now));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task WithdrawAnnouncementAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireAnnouncementPublisherAsync(now, ct);
        var notice = await database.Announcements.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AdministrationException("announcement.not_found", AdministrationError.NotFound);
        if (notice.WithdrawnAt is not null) { return; }
        notice.Withdraw(user, now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Guid> RequireAnnouncementPublisherAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.AnnouncementsPublish))) { throw Denied(); }
        return user;
    }
}
