namespace Komunidad.Application.Tenancy;

public sealed record DelinquencyItem(string UnitCode, int OverduePeriods, long OverdueDuesCentavos, long OutstandingCentavos);
public sealed record DelinquencyReport(DateOnly AsOf, int GraceDays, long TotalOverdueDuesCentavos, IReadOnlyList<DelinquencyItem> Units);
public sealed record GoodStandingReport(DateOnly AsOf, int TotalUnits, IReadOnlyList<string> UnitCodes);
