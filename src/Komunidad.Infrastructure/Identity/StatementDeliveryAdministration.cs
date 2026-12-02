using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class BillingRateAdministration
{
    public async Task<StatementDeliveryReceipt> DeliverStatementsAsync(Guid runId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.BillingRunsPost, ct);
        var run = await database.BillingRuns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == runId, ct)
            ?? throw new AdministrationException("billing.run_not_found", AdministrationError.NotFound);
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var remaining = await (from charge in database.DuesChargeEntries.AsNoTracking()
                               join unit in database.Units.AsNoTracking() on new { charge.TenantId, Id = charge.UnitId }
                                   equals new { unit.TenantId, unit.Id }
                               where charge.BillingRunId == runId && charge.SpaceId == null && !charge.DeveloperLiable &&
                                   !database.StatementDeliveries.Any(delivery => delivery.RunId == runId && delivery.UnitId == unit.Id)
                               join occupancy in database.UnitOccupancies.AsNoTracking().Where(x => x.Relation == OccupancyRelation.Tenant &&
                                   x.StartsOn <= today && x.EndsOn > today)
                                   on new { unit.TenantId, UnitId = unit.Id, unit.BillToOccupancyId }
                                   equals new { occupancy.TenantId, occupancy.UnitId, BillToOccupancyId = (Guid?)occupancy.Id } into occupants
                               from term in occupants.DefaultIfEmpty()
                               select new { UnitId = unit.Id, OccupancyId = (Guid?)term.Id, term.ResidentGrantId,
                                   StartsOn = (DateOnly?)term.StartsOn, term.EndsOn }).ToListAsync(ct);
        var allowed = await settingsResolver.GrantingRolesAsync([AssociationRole.Owner, AssociationRole.Resident],
            RolePermissions.UnitRead, now, ct);
        var developerBilled = await database.DuesChargeEntries.CountAsync(charge => charge.BillingRunId == runId &&
            charge.SpaceId == null && charge.DeveloperLiable, ct);
        var ids = remaining.Select(x => x.UnitId).ToArray();
        var grants = await (from grant in database.UnitGrants.AsNoTracking()
                            join member in database.Memberships.AsNoTracking()
                                on new { grant.TenantId, grant.UserId, grant.Role } equals new { member.TenantId, member.UserId, member.Role }
                            where ids.Contains(grant.UnitId) && allowed.Contains(grant.Role) && grant.RevokedAt == null &&
                                grant.StartsAt <= now && (grant.EndsAt == null || grant.EndsAt > now) &&
                                !member.IsRevoked && member.StartsAt <= now && (member.EndsAt == null || member.EndsAt > now)
                            select grant).ToListAsync(ct);
        var owners = grants.Where(x => x.Role == AssociationRole.Owner).ToLookup(x => x.UnitId);
        var residents = grants.Where(x => x.Role == AssociationRole.Resident).ToDictionary(x => x.Id);
        var delivered = 0;
        foreach (var unit in remaining)
        {
            UnitGrant? recipient = null;
            if (unit.OccupancyId is null)
            {
                var candidates = owners[unit.UnitId];
                if (candidates.Count() == 1) { recipient = candidates.Single(); }
            }
            else if (unit.ResidentGrantId is { } id && run.DueOn >= unit.StartsOn && run.DueOn < unit.EndsOn)
            {
                recipient = residents.GetValueOrDefault(id);
            }
            if (recipient is null) { continue; }
            database.StatementDeliveries.Add(new StatementDelivery(run, recipient, unit.OccupancyId, actor.UserId!.Value, now));
            delivered++;
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new StatementDeliveryReceipt(delivered, run.UnitCount - developerBilled - remaining.Count, remaining.Count - delivered);
    }
}

public sealed partial class UnitAccessAdministration
{
    public async Task<IReadOnlyList<ReceivedStatement>> ReadReceivedStatementsAsync(CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) { throw Denied(); }
        var allowed = await settings.GrantingRolesAsync(roles, RolePermissions.UnitRead, now, ct);
        var owners = UnitBillingAccess.OwnerGrants(database, user, now);
        var terms = UnitBillingAccess.BillToTerms(database, user, now);
        var canReceiveAsOwner = allowed.Contains(AssociationRole.Owner);
        var canReceiveAsTenant = allowed.Contains(AssociationRole.Resident);
        return await (from delivery in database.StatementDeliveries.AsNoTracking()
                      join run in database.BillingRuns.AsNoTracking()
                          on new { delivery.TenantId, Id = delivery.RunId } equals new { run.TenantId, run.Id }
                      join unit in database.Units.AsNoTracking()
                          on new { delivery.TenantId, Id = delivery.UnitId } equals new { unit.TenantId, unit.Id }
                      where delivery.RecipientId == user && (delivery.OccupancyId == null
                          ? canReceiveAsOwner && owners.Any(grant => grant.Id == delivery.GrantId)
                          : canReceiveAsTenant && terms.Any(term => term.Id == delivery.OccupancyId &&
                              term.ResidentGrantId == delivery.GrantId && term.StartsOn <= run.DueOn && term.EndsOn > run.DueOn))
                      orderby delivery.DeliveredAt descending, run.DueOn descending, unit.Code, run.Id
                      select new ReceivedStatement(run.Id, unit.Id, unit.Code, run.DueOn, delivery.DeliveredAt)).Take(20).ToListAsync(ct);
    }
}
