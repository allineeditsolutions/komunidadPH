using System.Data;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<PenaltyPreview> ReadPenaltyPreviewAsync(Guid unitId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var today = PlanToday(now);
        var access = await ResolveStatementAccessAsync(now, ct);
        if (!await access.FullUnits.AnyAsync(unit => unit.Id == unitId, ct) &&
            !await access.TenantTerms.AnyAsync(term => term.UnitId == unitId, ct)) { throw MissingUnit(); }
        var effective = await ReadPenaltySettingsAsync(now, ct);
        var rate = effective.Single(x => x.Key == SettingCatalog.MonthlyPenaltyPercent).Value.GetInt32();
        var graceDays = effective.Single(x => x.Key == "billing.grace_days").Value.GetInt32();
        if (await FindPenaltyRunAsync(today, ct) is not null) { return new PenaltyPreview(today, rate, graceDays, 0, [], true); }
        if (rate == 0) { return new PenaltyPreview(today, rate, graceDays, 0, []); }
        var estimates = (await ReadPenaltyEstimatesAsync(unitId, now, today, rate, graceDays, ct))
            .SelectMany(unit => unit.Charges).ToList();
        return new PenaltyPreview(today, rate, graceDays, estimates.Sum(x => x.EstimatedCentavos), estimates);
    }

    private async Task<List<UnitPenaltyEstimates>> ReadPenaltyEstimatesAsync(Guid? unitId, DateTimeOffset now,
        DateOnly today, int percent, int graceDays, CancellationToken ct)
    {
        var terms = ActiveBillToTerms(today);
        var charges = await ReadOverduePrincipalAsync(unitId, now, today, graceDays, ct);
        if (charges.Count == 0) { return []; }
        var openings = await database.UnitOpeningEntries.AsNoTracking().Where(x => (unitId == null || x.UnitId == unitId) &&
            x.AsOf <= today && x.PostedAt <= now && !terms.Any(term => term.UnitId == x.UnitId))
            .ToDictionaryAsync(x => x.UnitId, x => (decimal)x.AmountCentavos, ct);
        var payments = await UnitPaymentPostings(now, today, includeDeveloper: false).Where(x => (unitId == null || x.UnitId == unitId) &&
            !terms.Any(term => term.UnitId == x.UnitId && x.OriginalOn < term.StartsOn)).GroupBy(x => x.UnitId)
            .Select(group => new { group.Key, Amount = group.Sum(x => (decimal)x.AmountCentavos) })
            .ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var plans = await ReadStandingPlansAsync(now, today, ct, unitId);
        return charges.GroupBy(charge => new { charge.UnitId, charge.UnitCode }).Select(unit => new UnitPenaltyEstimates(
            unit.Key.UnitId, unit.Key.UnitCode, CalculatePenaltyEstimates(unit, openings.GetValueOrDefault(unit.Key.UnitId),
                payments.GetValueOrDefault(unit.Key.UnitId), plans.GetValueOrDefault(unit.Key.UnitId), percent))).ToList();
    }

    private Task<List<OverduePrincipal>> ReadOverduePrincipalAsync(Guid? unitId,
        DateTimeOffset now, DateOnly today, int graceDays, CancellationToken ct)
    {
        var overdueBefore = today.AddDays(-graceDays);
        var terms = ActiveBillToTerms(today);
        return (from charge in database.DuesChargeEntries.AsNoTracking()
                             join run in database.BillingRuns.AsNoTracking()
                                 on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
                             where !charge.DeveloperLiable && (unitId == null || charge.UnitId == unitId) && charge.AmountCentavos > 0 &&
                                 run.DueOn < overdueBefore && run.PostedAt <= now &&
                                 !terms.Any(term => term.UnitId == charge.UnitId && run.DueOn < term.StartsOn) &&
                                 !database.DuesReversals.Any(x => x.ChargeId == charge.Id && x.EffectiveOn <= today && x.PostedAt <= now)
                             join unit in database.Units.AsNoTracking()
                                 on new { charge.TenantId, Id = charge.UnitId } equals new { unit.TenantId, unit.Id }
                             join space in database.BillableSpaces.AsNoTracking()
                                 on new { charge.TenantId, charge.UnitId, charge.SpaceId }
                                 equals new { space.TenantId, space.UnitId, SpaceId = (Guid?)space.Id } into spaces
                             from space in spaces.DefaultIfEmpty()
                             orderby unit.Sequence, run.DueOn, charge.SpaceId != null, charge.Id
                             select new OverduePrincipal(charge.Id, unit.Id, unit.Code, charge.AmountCentavos,
                                 run.PostedAt, run.DueOn, space == null ? null : space.Code,
                                 database.ChargeDisputes.Any(x => x.ChargeId == charge.Id && x.FiledAt <= now && x.Waived == null))).ToListAsync(ct);
    }

    private static List<PenaltyEstimate> CalculatePenaltyEstimates(IEnumerable<OverduePrincipal> charges, decimal opening,
        decimal paid, StandingPlan? plan, int rate)
    {
        var available = Math.Max(0, paid - opening);
        var acceptedOn = plan is null ? (DateOnly?)null : PlanToday(plan.AcceptedAt);
        // Opening balances do not attract a penalty, but use the same oldest-first allocation as the ledger.
        var protectedPrincipal = Math.Max(0, (plan?.Progress.RemainingCentavos ?? 0) - Math.Max(0, opening - paid));
        var estimates = new List<PenaltyEstimate>();
        foreach (var charge in charges)
        {
            var unpaid = charge.AmountCentavos - (long)Math.Min(available, charge.AmountCentavos);
            available = Math.Max(0, available - charge.AmountCentavos);
            if (unpaid == 0) { continue; }
            var covered = plan is not null && charge.DueOn <= acceptedOn && charge.PostedAt <= plan.AcceptedAt
                ? (long)Math.Min(unpaid, protectedPrincipal) : 0;
            protectedPrincipal -= covered;
            var estimate = charge.DisputePaused ? 0 :
                (long)decimal.Round((unpaid - covered) * (decimal)rate / 100, 0, MidpointRounding.AwayFromZero);
            estimates.Add(new PenaltyEstimate(charge.Id, charge.DueOn, charge.SpaceCode, unpaid, covered, charge.DisputePaused, estimate));
        }
        return estimates;
    }

    private sealed record OverduePrincipal(Guid Id, Guid UnitId, string UnitCode, long AmountCentavos,
        DateTimeOffset PostedAt, DateOnly DueOn, string? SpaceCode, bool DisputePaused);
    private sealed record UnitPenaltyEstimates(Guid UnitId, string UnitCode, IReadOnlyList<PenaltyEstimate> Charges);
}
