namespace Komunidad.Application.Tenancy;

public sealed record AnnualFundInput(string Fund, long? OpeningCentavos, long? CollectionsCentavos, long? OtherMovementCentavos,
    long? VerifiedClosingCentavos, string? SourceReference, string? AdjustmentNote);
public sealed record SubmitAnnualReconciliation(Guid Id, string? LedgerSha256, IReadOnlyList<AnnualFundInput?>? Funds);
public sealed record DecideAnnualReconciliation(string? Outcome, string? Reference);
public sealed record AnnualReconciliationLedger(long NetCollectionsCentavos, IReadOnlyList<FinanceReportMonth> Months,
    IReadOnlyList<FinanceReportExpense> Expenses);
public sealed record AnnualReconciliationItem(Guid Id, Guid SubmittedBy, DateTimeOffset SubmittedAt, string? Outcome,
    DateTimeOffset? DecidedAt, string? DecisionReference, bool MatchesLedger, IReadOnlyList<AnnualFundInput> Funds,
    AnnualReconciliationLedger Ledger);
public sealed record AnnualReconciliationStatus(int Year, string LedgerSha256, AnnualReconciliationLedger Ledger,
    IReadOnlyList<AnnualReconciliationItem> Revisions, long? NextCursor);
public sealed record AnnualReconciliationFile(int Year, string Csv);
