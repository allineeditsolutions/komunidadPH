namespace Komunidad.Application.Tenancy;

public sealed record MonthlyCollections(DateOnly Month, long AmountCentavos);
public sealed record FinanceDashboard(DateOnly AsOf, IReadOnlyList<MonthlyCollections> Collections,
    int AssessedUnits, int FullyPaidUnits, long ReceivableCentavos, int DelinquentUnits, int PendingDeposits);
