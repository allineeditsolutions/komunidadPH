using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class MembershipAdministration(KomunidadDbContext database, AdministrationActor actor, TimeProvider clock)
    : IMembershipAdministration
{
    public async Task<AdministrationPage<MembershipItem>> ListAsync(long after, int limit, CancellationToken cancellationToken)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.RequireAsync(database, actor, clock, cancellationToken);
        var rows = await database.Memberships.AsNoTracking().Where(x => x.Sequence > after)
            .OrderBy(x => x.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
        var items = rows.Take(limit).Select(x => new MembershipItem(x.Sequence, x.UserId, x.Role.ToString(),
            x.StartsAt, x.EndsAt, x.IsRevoked)).ToList();
        return new AdministrationPage<MembershipItem>(items, rows.Count > limit ? items[^1].Sequence : null);
    }

    public async Task RevokeAsync(Guid userId, string role, string reason, CancellationToken cancellationToken)
    {
        if (reason is not ("access_revoked" or "officer_turnover" or "role_change"))
        {
            throw new AdministrationException("membership.invalid_reason");
        }
        var targetRole = AdministrationGuard.ParseRole(role);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        var roles = await AdministrationGuard.RequireAsync(database, actor, clock, cancellationToken);
        var canRevoke = RolePermissions.IsDeveloperStaff(targetRole)
            ? await DeveloperTeamAccess.TermAsync(database, actor.UserId!.Value, cancellationToken) > clock.GetUtcNow()
            : roles.Any(x => RolePermissions.CanAssign(x, targetRole));
        if (!canRevoke)
        {
            throw new AdministrationException("membership.role_not_delegable", AdministrationError.Forbidden);
        }
        var target = await database.Memberships.SingleOrDefaultAsync(x => x.UserId == userId && x.Role == targetRole, cancellationToken)
            ?? throw new AdministrationException("membership.not_found", AdministrationError.NotFound);
        if (target.IsRevoked) { await transaction.CommitAsync(cancellationToken); return; }
        var now = clock.GetUtcNow();
        if (await database.OfficerTurnovers.AnyAsync(x => x.CancelledAt == null && x.EffectiveAt > now &&
            x.Role == targetRole && ((x.OutgoingUserId == userId && x.EffectiveAt == target.EndsAt) ||
                                    (x.SuccessorUserId == userId && x.EffectiveAt == target.StartsAt)), cancellationToken))
        {
            throw new AdministrationException("turnover.cancel_before_revocation", AdministrationError.Conflict);
        }
        if (targetRole == AssociationRole.AssociationAdmin && target.StartsAt <= now && target.EndsAt > now &&
            await database.Memberships.CountAsync(x => x.Role == AssociationRole.AssociationAdmin && !x.IsRevoked &&
                x.StartsAt <= now && x.EndsAt > now, cancellationToken) <= 1)
        {
            throw new AdministrationException("membership.last_admin", AdministrationError.Conflict);
        }
        if (userId == actor.UserId)
        {
            throw new AdministrationException("membership.self_change_blocked", AdministrationError.Forbidden);
        }
        target.Revoke(reason);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
