using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    private IQueryable<PaymentPlan> LatestAcceptedPlans()
        => database.PaymentPlans.AsNoTracking().Where(plan => plan.AcceptedAt != null &&
            !database.PaymentPlans.Any(next => next.UnitId == plan.UnitId && next.AcceptedAt != null && next.Sequence > plan.Sequence));

    private async Task<Dictionary<Guid, PaymentPlanProgress>> ReadPlanCoverageAsync(
        IQueryable<PaymentPlan> plans, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var office = database.OfficePayments.AsNoTracking().Where(x => x.PostedAt <= now && x.ReceivedOn <= today &&
            !database.DeveloperDuesAllocations.Any(row => row.PaymentId == x.Id));
        var officeReversals = database.OfficePaymentReversals.AsNoTracking().Where(x => x.PostedAt <= now && x.EffectiveOn <= today);
        var deposits = from decision in database.BankDepositDecisions.AsNoTracking()
                       join deposit in database.BankDeposits.AsNoTracking()
                           on new { decision.TenantId, Id = decision.DepositId } equals new { deposit.TenantId, deposit.Id }
                       where decision.Approved && decision.DecidedAt <= now && decision.DecidedOn <= today
                       select new { deposit.Id, deposit.UnitId, deposit.AmountCentavos, decision.DecidedAt };
        var depositCorrections = database.BankDepositCorrections.AsNoTracking().Where(x => x.CorrectedAt <= now && x.CorrectedOn <= today);
        var duesOffsets = from reversal in database.DuesReversals.AsNoTracking()
                          join charge in database.DuesChargeEntries.AsNoTracking()
                              on new { reversal.TenantId, Id = reversal.ChargeId } equals new { charge.TenantId, charge.Id }
                          join run in database.BillingRuns.AsNoTracking()
                              on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
                          where !charge.DeveloperLiable && reversal.EffectiveOn <= today && reversal.PostedAt <= now
                          select new { reversal.UnitId, reversal.PostedAt, reversal.AmountCentavos, run.DueOn, RunPostedAt = run.PostedAt };
        var adjustments = duesOffsets.Concat(PostedPenaltyCredits(now, today)
            .Select(credit => new { credit.UnitId, credit.PostedAt, credit.AmountCentavos, DueOn = credit.AssessedOn, credit.RunPostedAt }));
        var totals = await (from plan in plans
                            where plan.AcceptedAt != null
                            let successorAt = database.PaymentPlans.Where(next => next.UnitId == plan.UnitId && next.Sequence > plan.Sequence)
                                .Min(next => next.AcceptedAt)
                            let acceptedOn = DateOnly.FromDateTime(plan.AcceptedAt!.Value.AddHours(8).UtcDateTime)
                            select new
                            {
                                Plan = plan,
                                Office = office.Where(x => x.UnitId == plan.UnitId && x.PostedAt > plan.AcceptedAt &&
                                    (successorAt == null || x.PostedAt < successorAt) &&
                                    !officeReversals.Any(r => r.PaymentId == x.Id && (successorAt == null || r.PostedAt < successorAt)))
                                    .Sum(x => (decimal)x.AmountCentavos),
                                Deposit = deposits.Where(x => x.UnitId == plan.UnitId && x.DecidedAt > plan.AcceptedAt &&
                                    (successorAt == null || x.DecidedAt < successorAt) &&
                                    !depositCorrections.Any(r => r.DepositId == x.Id && (successorAt == null || r.CorrectedAt < successorAt)))
                                    .Sum(x => (decimal)x.AmountCentavos),
                                Adjustment = adjustments.Where(x => x.UnitId == plan.UnitId && x.PostedAt > plan.AcceptedAt &&
                                    (successorAt == null || x.PostedAt < successorAt) && x.RunPostedAt <= plan.AcceptedAt && x.DueOn <= acceptedOn)
                                    .Sum(x => -(decimal)x.AmountCentavos)
                            }).ToListAsync(ct);
        return totals.ToDictionary(x => x.Plan.Id, x => AllocateInstallments(x.Plan, x.Office + x.Deposit, x.Adjustment, today));
    }

    private static PaymentPlanProgress AllocateInstallments(PaymentPlan plan, decimal payments, decimal adjustments, DateOnly today)
    {
        var paid = (long)Math.Min(plan.TotalCentavos, payments);
        var adjusted = (long)Math.Min(plan.TotalCentavos - paid, adjustments);
        var available = paid + adjusted;
        var regular = Math.DivRem(plan.TotalCentavos, plan.Months, out var extra);
        var installments = new List<PaymentPlanInstallment>(plan.Months);
        var overdue = 0L;
        var completed = 0;
        for (var index = 0; index < plan.Months; index++)
        {
            var dueOn = plan.FirstDueOn.AddMonths(index);
            var amount = regular + (index < extra ? 1 : 0);
            var covered = Math.Min(amount, available);
            available -= covered;
            if (covered == amount) { completed++; }
            if (dueOn < today) { overdue += amount - covered; }
            installments.Add(new PaymentPlanInstallment(dueOn, amount, covered));
        }
        return new PaymentPlanProgress(paid, adjusted, plan.TotalCentavos - paid - adjusted, overdue, completed, installments);
    }

    private async Task<Dictionary<Guid, StandingPlan>> ReadStandingPlansAsync(DateTimeOffset now, DateOnly today, CancellationToken ct,
        Guid? unitId = null)
    {
        var allowed = await settings.GrantingRolesAsync([AssociationRole.Owner], RolePermissions.UnitRead, now, ct);
        if (allowed.Count == 0) { return []; }
        var owners = ActivePlanOwners(now);
        var tenantUnits = TenantBilledPlanUnits(today);
        var plans = LatestAcceptedPlans().Where(plan => (unitId == null || plan.UnitId == unitId) && !tenantUnits.Contains(plan.UnitId) &&
            owners.Count(grant => grant.UnitId == plan.UnitId) == 1 && owners.Any(grant => grant.Id == plan.OwnerGrantId));
        var rows = await plans.Select(plan => new { plan.Id, plan.UnitId, plan.AcceptedAt }).ToListAsync(ct);
        if (rows.Count == 0) { return []; }
        var coverage = await ReadPlanCoverageAsync(plans, now, today, ct);
        return rows.Where(row => coverage[row.Id].OverdueCentavos == 0).ToDictionary(row => row.UnitId,
            row => new StandingPlan(row.AcceptedAt!.Value, coverage[row.Id]));
    }

    private sealed record StandingPlan(DateTimeOffset AcceptedAt, PaymentPlanProgress Progress);
}
