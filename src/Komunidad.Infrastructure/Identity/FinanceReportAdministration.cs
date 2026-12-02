using System.Data;
using System.Globalization;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<TransparencySummary> ReadTransparencyAsync(CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireTransparencyReadAsync(now, ct);

        var today = PlanToday(now);
        var start = new DateOnly(today.Year, 1, 1);
        var netCollections = await UnitPaymentPostings(now, today).Where(x => x.On >= start)
            .SumAsync(x => (decimal)x.AmountCentavos, ct);
        var expenses = await ApprovedExpenseEntries(start, today, now).GroupBy(x => x.Category)
            .Select(group => new { Category = group.Key, Total = group.Sum(x => (decimal)x.AmountCentavos) })
            .OrderByDescending(x => x.Total).ThenBy(x => x.Category).ToListAsync(ct);
        var ledger = await ReadFinanceLedgerAsync(now, today, ct, includeDelinquency: false);
        return new TransparencySummary(today, ReportAmount(netCollections), ReportAmount(expenses.Sum(x => x.Total)),
            ReportAmount(ledger.Receivables), ledger.Assessed, ledger.Paid,
            expenses.Select(x => new TransparencyExpense(x.Category, ReportAmount(x.Total))).ToList());
    }

    public async Task<MonthlyBoardPack> ReadMonthlyBoardPackAsync(DateOnly? month, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireFinanceReportsAsync(now, ct);
        var today = PlanToday(now);
        var current = new DateOnly(today.Year, today.Month, 1);
        var start = month ?? current;
        if (start.Day != 1 || start.Year < 2000 || start > current)
        {
            throw new AdministrationException("report.invalid_month");
        }
        var through = start == current ? today : start.AddMonths(1).AddDays(-1);
        var name = await database.Associations.Select(x => x.Name).SingleAsync(ct);
        var collections = (await ReadMonthlyReportCollectionsAsync(start, through, now, ct)).GetValueOrDefault(start.Month);
        var gross = collections?.Gross ?? 0;
        var adjustments = collections?.Adjustments ?? 0;
        var expenses = await ApprovedExpenseEntries(new DateOnly(start.Year, 1, 1), through, now)
            .GroupBy(x => new { x.Fund, x.Category })
            .Select(group => new
            {
                group.Key.Fund, group.Key.Category, Total = group.Sum(x => (decimal)x.AmountCentavos),
                MonthTotal = group.Sum(x => x.ExpenseOn >= start ? (decimal)x.AmountCentavos : 0),
            }).ToListAsync(ct);
        var approvedBudget = await BudgetRevisions(start.Year, now)
            .Where(x => x.Approved == true && x.DecidedAt <= now).Select(x => x.Lines).FirstOrDefaultAsync(ct);
        var planned = (approvedBudget is null ? [] : ReadBudgetLines(approvedBudget)).ToDictionary(x => (x.Fund, x.Category), x => x.AmountCentavos);
        var actual = expenses.ToDictionary(x => (x.Fund, x.Category), x => ReportAmount(x.Total));
        var budgetLines = planned.Keys.Union(actual.Keys).OrderBy(x => x.Fund, StringComparer.Ordinal)
            .ThenBy(x => x.Category, StringComparer.Ordinal)
            .Select(key => new BoardPackBudgetLine(key.Fund, key.Category, planned.GetValueOrDefault(key), actual.GetValueOrDefault(key)))
            .ToList();
        var openItems = new BoardPackOpenItems(
            await database.BankDeposits.CountAsync(x => x.SubmittedAt <= now &&
                !database.BankDepositDecisions.Any(d => d.DepositId == x.Id && d.DecidedAt <= now), ct),
            await database.ChargeDisputes.CountAsync(x => x.FiledAt <= now && (x.DecidedAt == null || x.DecidedAt > now), ct),
            await database.AssociationExpenses.CountAsync(x => x.SubmittedAt <= now && (x.DecidedAt == null || x.DecidedAt > now), ct),
            await database.AnnualBudgets.CountAsync(x => x.ProposedAt <= now && (x.DecidedAt == null || x.DecidedAt > now), ct),
            await database.SettingVersions.CountAsync(x => x.Layer == 3 && x.ProposedAt <= now &&
                !database.SettingDecisions.Any(d => d.VersionId == x.Id && d.DecidedAt <= now), ct));
        return new MonthlyBoardPack(name, start, through, today, ReportAmount(gross), ReportAmount(adjustments),
            ReportAmount(expenses.Sum(x => x.MonthTotal)), approvedBudget is not null, budgetLines, openItems);
    }

    public async Task<DelinquencyReport> ReadDelinquencyAsync(CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireUnitStandingReportsAsync(now, ct);

        var today = PlanToday(now);
        var ledger = await ReadFinanceLedgerAsync(now, today, ct);
        var ids = ledger.Delinquent.Keys.ToArray();
        var units = ids.Length == 0 ? [] : await database.Units.AsNoTracking().Where(unit => ids.Contains(unit.Id))
            .OrderBy(unit => unit.Code).ThenBy(unit => unit.Id).Select(unit => new { unit.Id, unit.Code }).ToListAsync(ct);
        var rows = units.Select(unit =>
        {
            var value = ledger.Delinquent[unit.Id];
            return new DelinquencyItem(unit.Code, value.OverduePeriods, ReportAmount(value.PastDue), ReportAmount(value.Balance));
        }).ToList();
        return new DelinquencyReport(today, ledger.GraceDays, ReportAmount(rows.Sum(row => (decimal)row.OverdueDuesCentavos)), rows);
    }

    public async Task<GoodStandingReport> ReadGoodStandingAsync(CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireUnitStandingReportsAsync(now, ct);

        var today = PlanToday(now);
        var ledger = await ReadFinanceLedgerAsync(now, today, ct);
        var units = await database.Units.AsNoTracking().OrderBy(unit => unit.Code)
            .Select(unit => new { unit.Id, unit.Code }).ToListAsync(ct);
        var inGoodStanding = units.Where(unit => !ledger.Delinquent.ContainsKey(unit.Id)).Select(unit => unit.Code).ToList();
        return new GoodStandingReport(today, units.Count, inGoodStanding);
    }

    public async Task<AnnualFinanceActivity> ReadAnnualActivityAsync(int? year, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireFinanceReportsAsync(now, ct);
        return await ReadAnnualActivityCoreAsync(year, now, ct);
    }

    private async Task<AnnualFinanceActivity> ReadAnnualActivityCoreAsync(int? year, DateTimeOffset now, CancellationToken ct)
    {
        var (start, through) = FinanceReportPeriod(year, now);
        var collections = await ReadMonthlyReportCollectionsAsync(start, through, now, ct);
        var expenses = await ApprovedExpenseEntries(start, through, now)
            .GroupBy(x => new { x.ExpenseOn.Month, x.Fund, x.Category })
            .Select(group => new { group.Key.Month, group.Key.Fund, group.Key.Category, Total = group.Sum(x => (decimal)x.AmountCentavos) })
            .ToListAsync(ct);
        var byMonth = expenses.ToLookup(x => x.Month);
        var months = Enumerable.Range(1, through.Month).Select(month =>
        {
            var posting = collections.GetValueOrDefault(month);
            var gross = posting?.Gross ?? 0;
            var adjustments = posting?.Adjustments ?? 0;
            return new FinanceReportMonth(new DateOnly(start.Year, month, 1), ReportAmount(gross), ReportAmount(adjustments),
                ReportAmount(gross + adjustments), ReportAmount(byMonth[month].Sum(x => x.Total)));
        }).ToList();
        var byPurpose = expenses.GroupBy(x => new { x.Fund, x.Category }).OrderBy(x => x.Key.Fund, StringComparer.Ordinal)
            .ThenBy(x => x.Key.Category, StringComparer.Ordinal)
            .Select(group => new FinanceReportExpense(group.Key.Fund, group.Key.Category, ReportAmount(group.Sum(x => x.Total)))).ToList();
        return new AnnualFinanceActivity(start.Year, through, now,
            ReportAmount(months.Sum(x => (decimal)x.NetCollectionsCentavos)),
            ReportAmount(expenses.Sum(x => x.Total)), months, byPurpose, start.Year < PlanToday(now).Year);
    }

    public async Task<CollectionsReportFile> ExportCollectionsAsync(int? year, CancellationToken ct)
    {
        MonthlyReportCollections[] rows;
        DateOnly start;
        DateOnly through;
        DateTimeOffset now;
        await using (var read = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
        {
            now = clock.GetUtcNow();
            await RequireFinanceReportsAsync(now, ct);
            (start, through) = FinanceReportPeriod(year, now);
            var collections = await ReadMonthlyReportCollectionsAsync(start, through, now, ct);
            rows = Enumerable.Range(1, through.Month).Select(month => collections.GetValueOrDefault(month) ?? new MonthlyReportCollections(month, 0, 0))
                .ToArray();
        }

        var csv = new StringBuilder("Month,Through,Gross collections PHP,Adjustments PHP,Net collections PHP\r\n");
        foreach (var row in rows)
        {
            csv.Append(CultureInfo.InvariantCulture,
                $"{new DateOnly(start.Year, row.Month, 1):yyyy-MM},{through:yyyy-MM-dd},{ReportAmount(row.Gross) / 100m:F2},{ReportAmount(row.Adjustments) / 100m:F2},{ReportAmount(row.Gross + row.Adjustments) / 100m:F2}\r\n");
        }
        await using var audit = await database.Database.BeginTransactionAsync(ct);
        await RequireFinanceReportsAsync(clock.GetUtcNow(), ct);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT komunidad.record_collections_export({start.Year}, {through}, {now})", ct);
        await audit.CommitAsync(ct);
        return new CollectionsReportFile(start.Year, csv.ToString());
    }

    private async Task<Dictionary<int, MonthlyReportCollections>> ReadMonthlyReportCollectionsAsync(DateOnly start,
        DateOnly through, DateTimeOffset now, CancellationToken ct)
        => await UnitPaymentPostings(now, through).Where(x => x.On >= start)
            .GroupBy(x => x.On.Month)
            .Select(group => new MonthlyReportCollections(group.Key,
                group.Sum(x => x.AmountCentavos > 0 ? (decimal)x.AmountCentavos : 0),
                group.Sum(x => x.AmountCentavos < 0 ? (decimal)x.AmountCentavos : 0)))
            .ToDictionaryAsync(x => x.Month, ct);

    private IQueryable<AssociationExpense> ApprovedExpenseEntries(DateOnly start, DateOnly through, DateTimeOffset now) =>
        database.AssociationExpenses.AsNoTracking()
            .Where(x => x.Approved == true && x.DecidedAt <= now && x.ExpenseOn >= start && x.ExpenseOn <= through);

    private async Task RequireFinanceReportsAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.FinanceReportsRead))) { throw Denied(); }
    }

    private async Task RequireUnitStandingReportsAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.UnitStandingReportsRead))) { throw Denied(); }
    }

    private static long ReportAmount(decimal cents) => Math.Abs(cents) <= BillingRun.MaxTotalCentavos ? (long)cents
        : throw new AdministrationException("report.total_out_of_range");

    private static (DateOnly Start, DateOnly Through) FinanceReportPeriod(int? year, DateTimeOffset now)
    {
        var today = PlanToday(now);
        var selected = year ?? today.Year;
        if (selected < 2000 || selected > today.Year) { throw new AdministrationException("report.invalid_year"); }
        return (new DateOnly(selected, 1, 1), selected == today.Year ? today : new DateOnly(selected, 12, 31));
    }

    private sealed record MonthlyReportCollections(int Month, decimal Gross, decimal Adjustments);
}
