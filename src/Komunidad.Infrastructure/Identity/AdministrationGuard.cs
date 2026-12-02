using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

internal static class AdministrationGuard
{
    internal static async Task LockTenantAsync(KomunidadDbContext database, CancellationToken cancellationToken)
        => await database.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT tenant_id FROM komunidad.associations WHERE tenant_id = {database.CurrentTenantId} FOR UPDATE
            """, cancellationToken);

    internal static async Task<List<AssociationRole>> RequireAsync(
        KomunidadDbContext database, AdministrationActor actor, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (actor.UserId is null || !actor.CompletedMfa)
        {
            throw new AdministrationException("membership.access_denied", AdministrationError.Forbidden);
        }
        var roles = await ActiveRolesAsync(database, actor.UserId.Value, clock.GetUtcNow(), cancellationToken);
        if (!roles.Any(x => RolePermissions.Grants(x, RolePermissions.UsersManage)))
        {
            throw new AdministrationException("membership.access_denied", AdministrationError.Forbidden);
        }
        return roles;
    }

    internal static Task<List<AssociationRole>> ActiveRolesAsync(KomunidadDbContext database, Guid userId,
        DateTimeOffset now, CancellationToken cancellationToken) => database.Memberships.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsRevoked && x.StartsAt <= now && (x.EndsAt == null || x.EndsAt > now))
            .Select(x => x.Role).ToListAsync(cancellationToken);

    internal static AssociationRole ParseRole(string role)
    {
        if (!Enum.TryParse<AssociationRole>(role, out var parsed) || !Enum.IsDefined(parsed) || parsed.ToString() != role)
        {
            throw new AdministrationException("membership.invalid_role");
        }
        return parsed;
    }

    internal static void ValidateCursor(long after, int limit)
    {
        if (after < 0 || limit is < 1 or > 100) { throw new AdministrationException("membership.invalid_cursor"); }
    }
}
