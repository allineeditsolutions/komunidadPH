namespace Komunidad.Application.Tenancy;

public sealed record FileChargeDisputeRequest(string Reason);
public sealed record DecideChargeDisputeRequest(bool? Waived, string Reason);
public sealed record ChargeDisputeItem(Guid ChargeId, string UnitCode, string? SpaceCode, DateOnly DueOn,
    long AmountCentavos, string Reason, DateTimeOffset FiledAt, string Status, bool CanDecide,
    string? DecisionReason, bool IsPenalty = false);
