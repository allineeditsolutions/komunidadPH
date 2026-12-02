namespace Komunidad.Application.Tenancy;

public sealed record BudgetLine(string Fund, string Category, long AmountCentavos);
public sealed record ProposeBudgetRequest(Guid Id, int Year, IReadOnlyList<BudgetLine> Lines);
public sealed record DeclineBudgetRequest(string Reason);
public sealed record BudgetRevision(Guid Id, IReadOnlyList<BudgetLine> Lines, DateTimeOffset? DecidedAt, bool CanDecide,
    string? DeclineReason);
public sealed record BudgetReport(int Year, DateOnly AsOf, BudgetRevision? Approved, BudgetRevision? Pending, BudgetRevision? LatestDecline,
    IReadOnlyList<BudgetLine> Actuals, IReadOnlyList<string> Categories, IReadOnlyList<string> Funds);
