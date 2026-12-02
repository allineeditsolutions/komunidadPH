using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

internal static class UnitBillingAccess
{
    public static IQueryable<UnitGrant> OwnerGrants(KomunidadDbContext database, Guid user, DateTimeOffset now)
        => ActiveGrants(database, user, now).Where(grant => grant.Role == AssociationRole.Owner);

    public static IQueryable<UnitOccupancy> BillToTerms(KomunidadDbContext database, Guid user, DateTimeOffset now)
        => from occupancy in LinkedTenantTerms(database, user, now)
           join unit in database.Units.AsNoTracking()
               on new { occupancy.TenantId, occupancy.UnitId, OccupancyId = (Guid?)occupancy.Id }
               equals new { unit.TenantId, UnitId = unit.Id, OccupancyId = unit.BillToOccupancyId }
           select occupancy;

    public static IQueryable<UnitOccupancy> LinkedTenantTerms(KomunidadDbContext database, Guid user, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var grants = ActiveGrants(database, user, now).Where(grant => grant.Role == AssociationRole.Resident);
        return database.UnitOccupancies.AsNoTracking().Where(occupancy => occupancy.Relation == OccupancyRelation.Tenant &&
            occupancy.StartsOn <= today && occupancy.EndsOn > today && grants.Any(grant => grant.TenantId == occupancy.TenantId &&
                grant.UnitId == occupancy.UnitId && grant.Id == occupancy.ResidentGrantId));
    }

    internal static IQueryable<Guid> LinkedTenantAccounts(KomunidadDbContext database, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        return from occupancy in database.UnitOccupancies.AsNoTracking()
               join grant in database.UnitGrants.AsNoTracking()
                   on new { occupancy.TenantId, occupancy.UnitId, GrantId = occupancy.ResidentGrantId }
                   equals new { grant.TenantId, grant.UnitId, GrantId = (Guid?)grant.Id }
               where occupancy.Relation == OccupancyRelation.Tenant && occupancy.StartsOn <= today && occupancy.EndsOn > today &&
                   grant.Role == AssociationRole.Resident && grant.RevokedAt == null && grant.StartsAt <= now &&
                   (grant.EndsAt == null || grant.EndsAt > now)
               select grant.UserId;
    }

    private static IQueryable<UnitGrant> ActiveGrants(KomunidadDbContext database, Guid user, DateTimeOffset now)
        => database.UnitGrants.AsNoTracking().Where(grant => grant.UserId == user && grant.RevokedAt == null &&
            grant.StartsAt <= now && (grant.EndsAt == null || grant.EndsAt > now));
}
