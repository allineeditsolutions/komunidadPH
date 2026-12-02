using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task FileChargeDisputeAsync(Guid unitId, Guid chargeId, FileChargeDisputeRequest request, CancellationToken ct)
    {
        var reason = DisputeReason(request.Reason);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var user = actor.UserId ?? throw Denied();
        var now = clock.GetUtcNow();
        var scope = await ResolveResidentBillingScopeAsync(unitId, user, now, ct);
        if (!scope.Owner && scope.Lease is null) { throw Denied(); }
        var charge = await database.DuesChargeEntries.AsNoTracking()
            .SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == chargeId && !x.DeveloperLiable && x.AmountCentavos > 0, ct);
        if (charge is null)
        {
            var penalty = await PostedPenaltyAmounts(now, PlanToday(now))
                .SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == chargeId, ct) ?? throw MissingDisputeCharge();
            if (!scope.Covers(penalty.OriginalDueOn) || !scope.Covers(penalty.AssessedOn)) { throw MissingDisputeCharge(); }
        }
        else
        {
            var dueOn = await database.BillingRuns.Where(x => x.Id == charge.BillingRunId).Select(x => x.DueOn).SingleAsync(ct);
            if (!scope.Covers(dueOn)) { throw MissingDisputeCharge(); }
        }
        var existing = await database.ChargeDisputes.AsNoTracking().SingleOrDefaultAsync(x => x.ChargeId == chargeId, ct);
        if (existing?.FiledBy == user && existing.Reason == reason) { return; }
        var credited = charge is null ? await database.PenaltyCredits.AnyAsync(x => x.PenaltyEntryId == chargeId, ct)
            : await database.DuesReversals.AnyAsync(x => x.ChargeId == chargeId, ct);
        if (existing is not null || credited)
        {
            throw new AdministrationException("dispute.charge_unavailable", AdministrationError.Conflict);
        }
        database.ChargeDisputes.Add(new ChargeDispute(database.CurrentTenantId!.Value, unitId, chargeId, charge is null, user, now, reason));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<AdministrationPage<ChargeDisputeItem>> ListChargeDisputesAsync(long? before, int limit, bool openOnly, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(before ?? 0, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var user = await RequireDisputeReviewerAsync(now, ct);
        var disputes = database.ChargeDisputes.AsNoTracking().Where(x => (before == null || x.Sequence < before) &&
            (!openOnly || x.Waived == null)).OrderByDescending(x => x.Sequence).Take(limit + 1);
        var rows = await (
            from dispute in disputes
            join dues in (from charge in database.DuesChargeEntries.AsNoTracking()
                          join run in database.BillingRuns.AsNoTracking() on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
                          select new { charge.Id, charge.SpaceId, run.DueOn, charge.AmountCentavos })
                on dispute.DuesChargeId equals (Guid?)dues.Id into dueCharges
            from due in dueCharges.DefaultIfEmpty()
            join penalty in PostedPenaltyAmounts(now, PlanToday(now)) on dispute.PenaltyEntryId equals (Guid?)penalty.Id into penaltyCharges
            from posted in penaltyCharges.DefaultIfEmpty()
            join unit in database.Units.AsNoTracking()
                on new { dispute.TenantId, Id = dispute.UnitId } equals new { unit.TenantId, unit.Id }
            join space in database.BillableSpaces.AsNoTracking()
                on new { dispute.TenantId, dispute.UnitId, SpaceId = dispute.PenaltyEntryId == null ? due.SpaceId : posted.SpaceId }
                    equals new { space.TenantId, space.UnitId, SpaceId = (Guid?)space.Id } into spaces
            from space in spaces.DefaultIfEmpty()
            orderby dispute.Sequence descending
            select new { dispute, unit.Code, SpaceCode = space == null ? null : space.Code,
                DueOn = dispute.PenaltyEntryId == null ? due.DueOn : posted.AssessedOn,
                Amount = dispute.PenaltyEntryId == null ? due.AmountCentavos : posted.AmountCentavos }).ToListAsync(ct);
        return new AdministrationPage<ChargeDisputeItem>(rows.Take(limit).Select(x =>
            new ChargeDisputeItem(x.dispute.ChargeId, x.Code, x.SpaceCode, x.DueOn, x.Amount, x.dispute.Reason,
                x.dispute.FiledAt, DisputeStatus(x.dispute.Waived), x.dispute.Waived == null && x.dispute.FiledBy != user,
                x.dispute.DecisionReason, x.dispute.PenaltyEntryId != null)).ToList(), rows.Count > limit ? rows[limit - 1].dispute.Sequence : null);
    }

    public async Task DecideChargeDisputeAsync(Guid chargeId, DecideChargeDisputeRequest request, CancellationToken ct)
    {
        var reason = DisputeReason(request.Reason);
        if (request.Waived is not { } waived) { throw new AdministrationException("dispute.invalid_decision"); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireDisputeReviewerAsync(now, ct);
        var dispute = await database.ChargeDisputes.SingleOrDefaultAsync(x => x.ChargeId == chargeId, ct)
            ?? throw new AdministrationException("dispute.not_found", AdministrationError.NotFound);
        if (dispute.FiledBy == user) { throw Denied(); }
        if (dispute.Waived is not null)
        {
            if (dispute.Waived == waived && dispute.DecisionReason == reason) { return; }
            throw new AdministrationException("dispute.already_decided", AdministrationError.Conflict);
        }
        if (waived)
        {
            if (dispute.PenaltyEntryId is { } penaltyId)
            {
                var penalty = await database.PenaltyEntries.AsNoTracking().SingleAsync(x => x.Id == penaltyId, ct);
                await AddPenaltyCreditAsync(penalty, reason, user, now, true, ct);
            }
            else
            {
                var charge = await database.DuesChargeEntries.AsNoTracking().SingleAsync(x => x.Id == chargeId, ct);
                await AddDuesReversalAsync(charge, reason, user, now, ct);
            }
            await database.SaveChangesAsync(ct);
        }
        dispute.Decide(waived, user, now, reason);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Guid> RequireDisputeReviewerAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.ChargeDisputesReview))) { throw Denied(); }
        return user;
    }

    private async Task<ResidentBillingScope> ResolveResidentBillingScopeAsync(Guid unitId, Guid user, DateTimeOffset now, CancellationToken ct)
    {
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) { return default; }
        var grantingRoles = await settings.GrantingRolesAsync(roles, RolePermissions.UnitRead, now, ct);
        if (grantingRoles.Contains(AssociationRole.Owner) &&
            await UnitBillingAccess.OwnerGrants(database, user, now).AnyAsync(x => x.UnitId == unitId, ct)) { return new(true, null); }
        return new(false, grantingRoles.Contains(AssociationRole.Resident)
            ? await UnitBillingAccess.BillToTerms(database, user, now).SingleOrDefaultAsync(x => x.UnitId == unitId, ct) : null);
    }

    private readonly record struct ResidentBillingScope(bool Owner, UnitOccupancy? Lease)
    {
        public bool Covers(DateOnly dueOn) => Owner || (Lease is not null && dueOn >= Lease.StartsOn && dueOn < Lease.EndsOn);
    }

    private static string DisputeStatus(bool? waived) => waived switch { true => "Waived", false => "Upheld", null => "Open" };

    private static AdministrationException MissingDisputeCharge() => new("dispute.charge_not_found", AdministrationError.NotFound);

    private static string DisputeReason(string? reason)
    {
        var trimmed = reason?.Trim();
        if (trimmed is not { Length: > 0 and <= 240 } || trimmed.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
        {
            throw new AdministrationException("dispute.invalid_reason");
        }
        return trimmed;
    }
}
