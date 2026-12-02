using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<PaymentPlanTerms> ReadPaymentPlanTermsAsync(Guid unitId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequirePlanManagerAsync(now, ct);
        return await ResolvePaymentPlanTermsAsync(unitId, now, ct);
    }

    public async Task<PaymentPlanItem> OfferPaymentPlanAsync(Guid unitId, OfferPaymentPlanRequest request, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || request.Months is not (3 or 6 or 12))
        {
            throw new AdministrationException("plan.invalid_terms");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var reviewer = await RequirePlanManagerAsync(now, ct);
        var existing = await database.PaymentPlans.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, ct);
        if (existing is not null)
        {
            if (existing.UnitId != unitId || existing.OfferedBy != reviewer || existing.Months != request.Months ||
                existing.TotalCentavos != request.ExpectedTotalCentavos || existing.FirstDueOn != request.ExpectedFirstDueOn ||
                existing.OwnerGrantId != request.ExpectedOwnerGrantId)
            {
                throw PlanConflict("plan.request_conflict");
            }
            var code = await database.Units.Where(x => x.Id == unitId).Select(x => x.Code).SingleAsync(ct);
            return await ReadPlanItemAsync(existing, code, now, ct);
        }
        var terms = await ResolvePaymentPlanTermsAsync(unitId, now, ct);
        if (terms.TotalCentavos != request.ExpectedTotalCentavos || terms.FirstDueOn != request.ExpectedFirstDueOn ||
            terms.OwnerGrantId != request.ExpectedOwnerGrantId)
        {
            throw PlanConflict("plan.terms_changed");
        }
        if (terms.TotalCentavos < request.Months) { throw new AdministrationException("plan.insufficient_balance"); }
        var owner = await database.UnitGrants.AsNoTracking().SingleAsync(x => x.Id == terms.OwnerGrantId, ct);
        if (owner.UserId == reviewer) { throw Denied(); }
        var plan = new PaymentPlan(request.Id, owner, terms.TotalCentavos, request.Months, terms.FirstDueOn, reviewer, now);
        database.PaymentPlans.Add(plan);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return PlanItem(plan, terms.UnitCode, PlanToday(now));
    }

    public async Task<AdministrationPage<PaymentPlanItem>> ListPaymentPlansAsync(long? before, int limit, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(before ?? 0, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequirePlanManagerAsync(now, ct);
        var plans = from plan in database.PaymentPlans.AsNoTracking()
                    join unit in database.Units.AsNoTracking()
                        on new { plan.TenantId, Id = plan.UnitId } equals new { unit.TenantId, unit.Id }
                    where before == null || plan.Sequence < before
                    orderby plan.Sequence descending
                    select new { plan, unit.Code };
        var rows = await plans.Take(limit + 1).ToListAsync(ct);
        var today = PlanToday(now);
        var ids = rows.Take(limit).Where(x => x.plan.AcceptedAt != null).Select(x => x.plan.Id).ToArray();
        var coverage = await ReadPlanCoverageAsync(database.PaymentPlans.AsNoTracking().Where(plan => ids.Contains(plan.Id)), now, today, ct);
        return new AdministrationPage<PaymentPlanItem>(rows.Take(limit).Select(x =>
                PlanItem(x.plan, x.Code, today, coverage.GetValueOrDefault(x.plan.Id))).ToList(),
            rows.Count > limit ? rows[limit - 1].plan.Sequence : null);
    }

    public async Task<PaymentPlanItem?> ReadOwnerPaymentPlanAsync(Guid unitId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var user = actor.UserId ?? throw Denied();
        if (!(await ResolveResidentBillingScopeAsync(unitId, user, now, ct)).Owner) { throw Denied(); }
        var grants = UnitBillingAccess.OwnerGrants(database, user, now);
        var plan = await database.PaymentPlans.AsNoTracking().Where(x => x.UnitId == unitId && x.OwnerId == user &&
            x.WithdrawnAt == null && grants.Any(grant => grant.Id == x.OwnerGrantId))
            .OrderByDescending(x => x.Sequence).FirstOrDefaultAsync(ct);
        if (plan is null) { return null; }
        var code = await database.Units.Where(x => x.Id == unitId).Select(x => x.Code).SingleAsync(ct);
        return await ReadPlanItemAsync(plan, code, now, ct);
    }

    public async Task AcceptPaymentPlanAsync(Guid unitId, Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = actor.UserId ?? throw Denied();
        if (!(await ResolveResidentBillingScopeAsync(unitId, user, now, ct)).Owner) { throw Denied(); }
        var grants = UnitBillingAccess.OwnerGrants(database, user, now);
        var plan = await database.PaymentPlans.SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == id && x.OwnerId == user, ct)
            ?? throw MissingPaymentPlan();
        if (!await grants.AnyAsync(grant => grant.Id == plan.OwnerGrantId, ct)) { throw MissingPaymentPlan(); }
        if (plan.AcceptedAt is not null) { return; }
        var today = PlanToday(now);
        if (plan.WithdrawnAt is not null || plan.FirstDueOn <= today) { throw PlanConflict("plan.offer_closed"); }
        var owner = await ResolvePlanOwnerAsync(unitId, today, now, ct);
        if (owner?.Id != plan.OwnerGrantId) { throw PlanConflict("plan.owner_changed"); }
        var statement = await ReadStatementCoreAsync(unitId, today, 0, 1, now, now, ct);
        if (statement.BalanceCentavos != plan.TotalCentavos) { throw PlanConflict("plan.terms_changed"); }
        await RequirePreviousPlanCompletedAsync(unitId, now, today, ct);
        plan.Accept(now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task WithdrawPaymentPlanAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var reviewer = await RequirePlanManagerAsync(now, ct);
        var plan = await database.PaymentPlans.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw MissingPaymentPlan();
        if (plan.AcceptedAt is not null) { throw PlanConflict("plan.offer_closed"); }
        if (plan.WithdrawnAt is not null) { return; }
        plan.Withdraw(reviewer, now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<PaymentPlanTerms> ResolvePaymentPlanTermsAsync(Guid unitId, DateTimeOffset now, CancellationToken ct)
    {
        var today = PlanToday(now);
        var statement = await ReadStatementCoreAsync(unitId, today, 0, 1, now, now, ct);
        if (await database.PaymentPlans.AnyAsync(x => x.UnitId == unitId && x.WithdrawnAt == null && x.AcceptedAt == null, ct))
        {
            throw PlanConflict("plan.already_offered");
        }
        await RequirePreviousPlanCompletedAsync(unitId, now, today, ct);
        if (statement.BalanceCentavos < 3) { throw new AdministrationException("plan.insufficient_balance"); }
        var owner = await ResolvePlanOwnerAsync(unitId, today, now, ct) ?? throw PlanConflict("plan.owner_unavailable");
        var firstDueOn = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        return new PaymentPlanTerms(statement.UnitCode, statement.BalanceCentavos, firstDueOn, owner.Id);
    }

    private async Task<UnitGrant?> ResolvePlanOwnerAsync(Guid unitId, DateOnly today, DateTimeOffset now, CancellationToken ct)
    {
        var allowed = await settings.GrantingRolesAsync([AssociationRole.Owner], RolePermissions.UnitRead, now, ct);
        if (allowed.Count == 0 || await TenantBilledPlanUnits(today).ContainsAsync(unitId, ct)) { return null; }
        var owners = await ActivePlanOwners(now).Where(grant => grant.UnitId == unitId)
            .OrderBy(grant => grant.Id).Take(2).ToListAsync(ct);
        return owners.Count == 1 ? owners[0] : null;
    }

    private IQueryable<Guid> TenantBilledPlanUnits(DateOnly today) => ActiveBillToTerms(today).Select(term => term.UnitId);

    private IQueryable<UnitOccupancy> ActiveBillToTerms(DateOnly today) =>
        from unit in database.Units.AsNoTracking()
        join term in database.UnitOccupancies.AsNoTracking()
            on new { unit.TenantId, UnitId = unit.Id, unit.BillToOccupancyId } equals new { term.TenantId, term.UnitId, BillToOccupancyId = (Guid?)term.Id }
        where term.Relation == OccupancyRelation.Tenant && term.StartsOn <= today && term.EndsOn > today
        select term;

    private IQueryable<UnitGrant> ActivePlanOwners(DateTimeOffset now) =>
        from grant in database.UnitGrants.AsNoTracking()
        join member in database.Memberships.AsNoTracking()
            on new { grant.TenantId, grant.UserId, grant.Role } equals new { member.TenantId, member.UserId, member.Role }
        where grant.Role == AssociationRole.Owner && grant.RevokedAt == null &&
            grant.StartsAt <= now && (grant.EndsAt == null || grant.EndsAt > now) &&
            !member.IsRevoked && member.StartsAt <= now && (member.EndsAt == null || member.EndsAt > now)
        select grant;

    private async Task RequirePreviousPlanCompletedAsync(Guid unitId, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var coverage = await ReadPlanCoverageAsync(LatestAcceptedPlans().Where(plan => plan.UnitId == unitId), now, today, ct);
        if (coverage.Values.Any(plan => plan.RemainingCentavos > 0)) { throw PlanConflict("plan.already_offered"); }
    }

    private async Task<Guid> RequirePlanManagerAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.PaymentPlansManage))) { throw Denied(); }
        return user;
    }

    private async Task<PaymentPlanItem> ReadPlanItemAsync(PaymentPlan plan, string code, DateTimeOffset now, CancellationToken ct)
    {
        var today = PlanToday(now);
        if (plan.AcceptedAt is null) { return PlanItem(plan, code, today); }
        var coverage = await ReadPlanCoverageAsync(database.PaymentPlans.AsNoTracking().Where(x => x.Id == plan.Id), now, today, ct);
        return PlanItem(plan, code, today, coverage[plan.Id]);
    }

    private static PaymentPlanItem PlanItem(PaymentPlan plan, string code, DateOnly today, PaymentPlanProgress? progress = null) =>
        new(plan.Id, plan.UnitId, code, plan.TotalCentavos, plan.Months, plan.FirstDueOn,
            plan.WithdrawnAt is not null ? "Withdrawn" :
            progress is not null ? progress.RemainingCentavos == 0 ? "Completed" : progress.OverdueCentavos > 0 ? "Behind" : "Current" :
            today >= plan.FirstDueOn ? "Expired" : "Awaiting owner acceptance", plan.AcceptedAt, progress);

    private static DateOnly PlanToday(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);

    private static AdministrationException PlanConflict(string code) => new(code, AdministrationError.Conflict);

    private static AdministrationException MissingPaymentPlan() => new("plan.not_found", AdministrationError.NotFound);
}
