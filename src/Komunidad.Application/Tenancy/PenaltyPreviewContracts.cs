namespace Komunidad.Application.Tenancy;

public sealed record PenaltyPreview(DateOnly AsOf, int MonthlyPercent, int GraceDays, long TotalEstimatedCentavos,
    IReadOnlyList<PenaltyEstimate> Charges, bool PeriodPosted = false);

public sealed record PenaltyEstimate(Guid ChargeId, DateOnly DueOn, string? SpaceCode, long OutstandingCentavos,
    long PlanProtectedCentavos, bool DisputePaused, long EstimatedCentavos);

public sealed record PostPenaltyRunRequest(DateOnly AssessedOn, string ReviewHash);
public sealed record PenaltyRunItem(Guid Id, DateOnly AssessedOn, int MonthlyPercent, int EntryCount, long TotalCentavos);
public sealed record PenaltyRunLine(Guid UnitId, string UnitCode, Guid ChargeId, DateOnly DueOn, string? SpaceCode,
    long PrincipalCentavos, long AmountCentavos);
public sealed record PenaltyRunReview(DateOnly AssessedOn, int MonthlyPercent, int GraceDays, string? ReviewHash,
    long? TotalCentavos, IReadOnlyList<PenaltyRunLine> Lines, PenaltyRunItem? PostedRun = null);
