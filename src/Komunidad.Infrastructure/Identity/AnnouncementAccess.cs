using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

internal static class AnnouncementAccess
{
    internal static async Task<bool> CanReadAsync(KomunidadDbContext database, IReadOnlyCollection<AssociationRole> roles,
        Guid user, DateTimeOffset now, CancellationToken ct)
        => roles.Any(role => role != AssociationRole.Resident && RolePermissions.Grants(role, RolePermissions.AnnouncementsRead)) ||
            (roles.Contains(AssociationRole.Resident) && await UnitBillingAccess.LinkedTenantTerms(database, user, now).AnyAsync(ct));

    internal static IQueryable<Guid> EligibleRecipients(KomunidadDbContext database, DateTimeOffset now)
    {
        var linkedResidents = UnitBillingAccess.LinkedTenantAccounts(database, now);
        return database.Memberships.AsNoTracking().Where(member => !member.IsRevoked && member.StartsAt <= now &&
                (member.EndsAt == null || member.EndsAt > now) && (member.Role == AssociationRole.Owner ||
                    (member.Role == AssociationRole.Resident && linkedResidents.Contains(member.UserId))))
            .Select(member => member.UserId).Distinct();
    }
}
