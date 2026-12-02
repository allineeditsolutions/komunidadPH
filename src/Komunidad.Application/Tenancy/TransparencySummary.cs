namespace Komunidad.Application.Tenancy;

public sealed record TransparencySummary(DateOnly AsOf, long NetCollectionsCentavos, long ApprovedExpensesCentavos,
    long ReceivablesCentavos, int AssessedUnits, int FullyPaidUnits, IReadOnlyList<TransparencyExpense> Expenses);

public sealed record TransparencyExpense(string Category, long AmountCentavos);
