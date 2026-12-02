namespace Komunidad.Domain.Tenancy;

public sealed class ChargeDispute
{
    public Guid TenantId { get; private set; }
    public Guid ChargeId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid? DuesChargeId { get; private set; }
    public Guid? PenaltyEntryId { get; private set; }
    public long Sequence { get; private set; }
    public Guid FiledBy { get; private set; }
    public DateTimeOffset FiledAt { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public bool? Waived { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionReason { get; private set; }

    private ChargeDispute() { }

    public ChargeDispute(Guid tenantId, Guid unitId, Guid chargeId, bool isPenalty, Guid filedBy, DateTimeOffset filedAt, string reason)
    {
        TenantId = tenantId;
        ChargeId = chargeId;
        UnitId = unitId;
        DuesChargeId = isPenalty ? null : chargeId;
        PenaltyEntryId = isPenalty ? chargeId : null;
        FiledBy = filedBy;
        FiledAt = filedAt;
        Reason = reason;
    }

    public void Decide(bool waived, Guid decidedBy, DateTimeOffset decidedAt, string reason)
    {
        Waived = waived;
        DecidedBy = decidedBy;
        DecidedAt = decidedAt;
        DecisionReason = reason;
    }
}
