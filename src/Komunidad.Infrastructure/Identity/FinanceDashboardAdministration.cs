using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<FinanceDashboard> ReadFinanceDashboardAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = PlanToday(now);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.FinanceDashboardRead))) { throw Denied(); }

        var ledger = await ReadFinanceLedgerAsync(now, today, ct);
        var firstMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        var monthly = await UnitPaymentPostings(now, today).Where(x => x.On >= firstMonth).GroupBy(x => new { x.On.Year, x.On.Month })
            .Select(group => new { group.Key.Year, group.Key.Month, Amount = group.Sum(x => (decimal)x.AmountCentavos) }).ToListAsync(ct);
        var amountsByMonth = monthly.ToDictionary(x => new DateOnly(x.Year, x.Month, 1), x => x.Amount);
        var collections = Enumerable.Range(0, 12).Select(index => firstMonth.AddMonths(index))
            .Select(month => new MonthlyCollections(month, DashboardAmount(amountsByMonth.GetValueOrDefault(month)))).ToList();
        var pending = await database.BankDeposits.CountAsync(deposit =>
            !database.BankDepositDecisions.Any(decision => decision.DepositId == deposit.Id), ct);
        return new FinanceDashboard(today, collections, ledger.Assessed, ledger.Paid, DashboardAmount(ledger.Receivables),
            ledger.Delinquent.Count, pending);
    }

    internal async Task<PortfolioMetrics> ReadPortfolioMetricsInTransactionAsync(DateTimeOffset now, DateOnly today,
        CancellationToken ct)
    {
        var ledger = await ReadFinanceLedgerAsync(now, today, ct, includeDelinquency: false);
        var month = new DateOnly(today.Year, today.Month, 1);
        var collected = await UnitPaymentPostings(now, today).Where(x => x.On >= month)
            .SumAsync(x => (decimal)x.AmountCentavos, ct);
        var units = await database.Units.CountAsync(ct);
        var open = await database.MaintenanceRequests.CountAsync(x => x.Status != MaintenanceStatus.Resolved, ct);
        var next = await database.ComplianceDeadlines.AsNoTracking().Where(x => x.CompletedAt == null && x.DueOn >= today)
            .OrderBy(x => x.DueOn).ThenBy(x => x.Title).ThenBy(x => x.Id)
            .Select(x => new PortfolioDeadline(x.Title, x.DueOn)).FirstOrDefaultAsync(ct);
        return new PortfolioMetrics(units, ledger.Assessed, ledger.Paid, DashboardAmount(collected),
            DashboardAmount(ledger.Receivables), open, next);
    }

    internal async Task<int?> ReadProjectCollectionRateInTransactionAsync(DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var ledger = await ReadFinanceLedgerAsync(now, today, ct, includeDelinquency: false);
        return ledger.Assessed == 0 ? null : (int)Math.Round(100m * ledger.Paid / ledger.Assessed, MidpointRounding.AwayFromZero);
    }

    private async Task<FinanceLedgerStanding> ReadFinanceLedgerAsync(DateTimeOffset now, DateOnly today, CancellationToken ct,
        bool includeDelinquency = true)
    {
        var graceDays = 0;
        if (includeDelinquency)
        {
            var type = await database.Associations.Select(x => x.Type).SingleAsync(ct);
            var effectiveSettings = await settings.ResolveAsync(type, now, ct);
            graceDays = effectiveSettings.Single(item => item.Key == "billing.grace_days").Value.GetInt32();
        }
        var overdueBefore = today.AddDays(-graceDays);
        var openings = await database.UnitOpeningEntries.AsNoTracking().Where(x => x.AsOf <= today && x.PostedAt <= now)
            .ToDictionaryAsync(x => x.UnitId, x => (decimal)x.AmountCentavos, ct);
        var charges = from charge in database.DuesChargeEntries.AsNoTracking()
                      join run in database.BillingRuns.AsNoTracking()
                          on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
                      where !charge.DeveloperLiable && run.DueOn <= today && run.PostedAt <= now
                      join reversal in database.DuesReversals.AsNoTracking().Where(x => x.EffectiveOn <= today && x.PostedAt <= now)
                          on new { charge.TenantId, ChargeId = charge.Id } equals new { reversal.TenantId, reversal.ChargeId } into reversals
                      from reversal in reversals.DefaultIfEmpty()
                      select new { charge.UnitId, run.DueOn, run.PostedAt, Amount = charge.AmountCentavos + ((long?)reversal.AmountCentavos ?? 0) };
        var periods = (await charges.GroupBy(x => new { x.UnitId, x.DueOn, x.PostedAt })
            .Select(group => new { group.Key.UnitId, group.Key.DueOn, group.Key.PostedAt, Amount = group.Sum(x => (decimal)x.Amount) })
            .ToListAsync(ct)).ToLookup(x => x.UnitId);
        var postings = UnitPaymentPostings(now, today, includeDeveloper: false);
        var credits = await postings.GroupBy(x => x.UnitId)
            .Select(group => new { UnitId = group.Key, Amount = group.Sum(x => (decimal)x.AmountCentavos) })
            .ToDictionaryAsync(x => x.UnitId, x => x.Amount, ct);
        var assessed = 0;
        var paid = 0;
        var delinquent = new Dictionary<Guid, DelinquentBalance>();
        decimal receivables = 0;
        var standingPlans = includeDelinquency ? await ReadStandingPlansAsync(now, today, ct) : [];
        var penalties = await PostedPenaltyAmounts(now, today).GroupBy(row => row.UnitId)
            .Select(group => new { UnitId = group.Key, Total = group.Sum(row => (decimal)row.AmountCentavos) })
            .ToDictionaryAsync(row => row.UnitId, row => row.Total, ct);
        var penaltyCredits = await PostedPenaltyCredits(now, today).GroupBy(row => row.UnitId)
            .Select(group => new { UnitId = group.Key, Total = group.Sum(row => (decimal)row.AmountCentavos) })
            .ToDictionaryAsync(row => row.UnitId, row => row.Total, ct);
        var developerBalances = await DeveloperDuesLedger.Charges(database, now, today).Where(row => row.DueOn <= today)
            .GroupBy(row => row.UnitId)
            .Select(group => new { UnitId = group.Key, Amount = group.Sum(row => row.OutstandingCentavos) })
            .ToDictionaryAsync(row => row.UnitId, row => row.Amount, ct);
        foreach (var unitId in openings.Keys.Union(periods.Select(group => group.Key)).Union(developerBalances.Keys))
        {
            assessed++;
            var opening = openings.GetValueOrDefault(unitId);
            var credit = credits.GetValueOrDefault(unitId);
            var dues = periods[unitId];
            var principalBalance = opening + dues.Sum(row => row.Amount) - credit;
            var balance = principalBalance + penalties.GetValueOrDefault(unitId) + penaltyCredits.GetValueOrDefault(unitId);
            var developerBalance = developerBalances.GetValueOrDefault(unitId);
            receivables += developerBalance;
            if (balance <= 0)
            {
                if (developerBalance == 0) { paid++; }
                continue;
            }
            receivables += balance;
            if (!includeDelinquency) { continue; }
            int overduePeriods;
            decimal pastDue;
            if (standingPlans.TryGetValue(unitId, out var plan))
            {
                var acceptedOn = PlanToday(plan.AcceptedAt);
                var outsidePlan = dues.Where(row => row.DueOn > acceptedOn || row.PostedAt > plan.AcceptedAt).ToList();
                var olderDues = dues.Where(row => row.DueOn <= acceptedOn && row.PostedAt <= plan.AcceptedAt);
                var outsideTotal = outsidePlan.Sum(row => row.Amount);
                var outsideBalance = Math.Max(0, principalBalance - plan.Progress.RemainingCentavos);
                var restored = Math.Max(0, outsideBalance - outsideTotal);
                var older = ReadUnpaidPeriods(olderDues.Select(row => (row.DueOn, row.Amount)), overdueBefore,
                    Math.Max(0, olderDues.Sum(row => row.Amount) - restored));
                var newer = ReadUnpaidPeriods(outsidePlan.Select(row => (row.DueOn, row.Amount)), overdueBefore,
                    Math.Max(0, outsideTotal - outsideBalance));
                overduePeriods = older.Count + newer.Count;
                pastDue = older.Amount + newer.Amount;
            }
            else
            {
                (overduePeriods, pastDue) = ReadUnpaidPeriods(dues.Select(row => (row.DueOn, row.Amount)), overdueBefore,
                    Math.Max(0, credit - opening));
            }
            if (overduePeriods >= 2) { delinquent.Add(unitId, new DelinquentBalance(overduePeriods, pastDue, balance)); }
        }
        return new FinanceLedgerStanding(assessed, paid, receivables, graceDays, delinquent);
    }

    private IQueryable<UnitPaymentPosting> UnitPaymentPostings(DateTimeOffset now, DateOnly today, bool includeDeveloper = true)
    {
        var office = database.OfficePayments.AsNoTracking()
            .Where(x => x.ReceivedOn <= today && x.PostedAt <= now &&
                (includeDeveloper || !database.DeveloperDuesAllocations.Any(row => row.PaymentId == x.Id)))
            .Select(x => new UnitPaymentPosting { UnitId = x.UnitId, On = x.ReceivedOn, OriginalOn = x.ReceivedOn, AmountCentavos = x.AmountCentavos });
        var officeOffsets = from reversal in database.OfficePaymentReversals.AsNoTracking()
                            join payment in database.OfficePayments.AsNoTracking()
                                on new { reversal.TenantId, Id = reversal.PaymentId } equals new { payment.TenantId, payment.Id }
                            where reversal.EffectiveOn <= today && reversal.PostedAt <= now &&
                                (includeDeveloper || !database.DeveloperDuesAllocations.Any(row => row.PaymentId == payment.Id))
                            select new UnitPaymentPosting { UnitId = reversal.UnitId, On = reversal.EffectiveOn,
                                OriginalOn = payment.ReceivedOn, AmountCentavos = -reversal.AmountCentavos };
        var deposits = from decision in database.BankDepositDecisions.AsNoTracking()
                       join deposit in database.BankDeposits.AsNoTracking()
                           on new { decision.TenantId, Id = decision.DepositId } equals new { deposit.TenantId, deposit.Id }
                       where decision.Approved && decision.DecidedOn <= today && decision.DecidedAt <= now
                       select new UnitPaymentPosting { UnitId = deposit.UnitId, On = decision.DecidedOn,
                           OriginalOn = decision.DecidedOn, AmountCentavos = deposit.AmountCentavos };
        var depositOffsets = from correction in database.BankDepositCorrections.AsNoTracking()
                             join deposit in database.BankDeposits.AsNoTracking()
                                 on new { correction.TenantId, Id = correction.DepositId } equals new { deposit.TenantId, deposit.Id }
                             join decision in database.BankDepositDecisions.AsNoTracking()
                                 on new { correction.TenantId, correction.DepositId } equals new { decision.TenantId, decision.DepositId }
                             where correction.CorrectedOn <= today && correction.CorrectedAt <= now
                             select new UnitPaymentPosting { UnitId = deposit.UnitId, On = correction.CorrectedOn,
                                 OriginalOn = decision.DecidedOn, AmountCentavos = -deposit.AmountCentavos };
        return office.Concat(officeOffsets).Concat(deposits).Concat(depositOffsets);
    }

    private sealed class UnitPaymentPosting
    {
        public Guid UnitId { get; init; }
        public DateOnly On { get; init; }
        public DateOnly OriginalOn { get; init; }
        public long AmountCentavos { get; init; }
    }

    private static (int Count, decimal Amount) ReadUnpaidPeriods(IEnumerable<(DateOnly DueOn, decimal Amount)> periods,
        DateOnly overdueBefore, decimal available)
    {
        var overdue = 0;
        decimal amount = 0;
        foreach (var row in periods.Where(row => row.Amount > 0 && row.DueOn < overdueBefore).OrderBy(row => row.DueOn))
        {
            if (row.Amount > available)
            {
                overdue++;
                amount += row.Amount - available;
            }
            available = Math.Max(0, available - row.Amount);
        }
        return (overdue, amount);
    }

    private sealed record DelinquentBalance(int OverduePeriods, decimal PastDue, decimal Balance);
    private sealed record FinanceLedgerStanding(int Assessed, int Paid, decimal Receivables, int GraceDays,
        IReadOnlyDictionary<Guid, DelinquentBalance> Delinquent);

    private static long DashboardAmount(decimal amount) => Math.Abs(amount) <= BillingRun.MaxTotalCentavos ? (long)amount
        : throw new AdministrationException("dashboard.total_out_of_range");
}
