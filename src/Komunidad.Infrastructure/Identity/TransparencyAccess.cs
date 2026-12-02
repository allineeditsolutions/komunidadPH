using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

internal static class TransparencyAccess
{
    // Use the same audience check for navigation, middleware, and the summary snapshot.
    internal static async Task<bool> CanReadAsync(KomunidadDbContext database, IReadOnlyCollection<AssociationRole> roles,
        Guid user, DateTimeOffset now, CancellationToken ct)
    {
        if (roles.Any(role => role != AssociationRole.Resident && RolePermissions.Grants(role, RolePermissions.TransparencyRead)))
        {
            return true;
        }
        if (!roles.Contains(AssociationRole.Resident) ||
            !await UnitBillingAccess.LinkedTenantTerms(database, user, now).AnyAsync(ct))
        {
            return false;
        }
        var type = await database.Associations.Select(x => x.Type).SingleAsync(ct);
        var effective = await new SettingsResolver(database).ResolveAsync(type, now, ct);
        return effective.Single(item => item.Key == SettingCatalog.TenantTransparency).Value.GetBoolean();
    }
}
