namespace Komunidad.Application.Tenancy;

public sealed record PortfolioDeadline(string Title, DateOnly DueOn);
public sealed record PortfolioMetrics(int Units, int AssessedUnits, int FullyPaidUnits, long MonthlyCollectionsCentavos,
    long ReceivableCentavos, int OpenRequests, PortfolioDeadline? NextDeadline);
public sealed record PortfolioAssociation(Guid TenantId, string Name, string AssociationType, PortfolioMetrics? Metrics);
public sealed record PropertyPortfolio(DateOnly AsOf, IReadOnlyList<PortfolioAssociation> Associations);
