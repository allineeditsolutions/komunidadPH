namespace Komunidad.Application.Tenancy;

public sealed record FinanceReportMonth(DateOnly Month, long GrossCollectionsCentavos, long CollectionAdjustmentsCentavos,
    long NetCollectionsCentavos, long ApprovedExpensesCentavos);
public sealed record FinanceReportExpense(string Fund, string Category, long AmountCentavos);
public sealed record AnnualFinanceActivity(int Year, DateOnly Through, DateTimeOffset GeneratedAt, long NetCollectionsCentavos,
    long ApprovedExpensesCentavos, IReadOnlyList<FinanceReportMonth> Months, IReadOnlyList<FinanceReportExpense> Expenses,
    bool IsClosedYear = false);
public sealed record CollectionsReportFile(int Year, string Csv);
