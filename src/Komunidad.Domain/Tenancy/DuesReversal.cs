namespace Komunidad.Domain.Tenancy;

public sealed class DuesReversal
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid ChargeId { get; private set; }
    public long AmountCentavos { get; private set; }
    public DateOnly EffectiveOn { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid PostedBy { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }

    private DuesReversal() { }

    public DuesReversal(DuesChargeEntry charge, DateOnly effectiveOn, string reason, Guid postedBy, DateTimeOffset postedAt)
    {
        TenantId = charge.TenantId;
        Id = Guid.NewGuid();
        UnitId = charge.UnitId;
        ChargeId = charge.Id;
        AmountCentavos = -charge.AmountCentavos;
        EffectiveOn = effectiveOn;
        Reason = reason;
        PostedBy = postedBy;
        PostedAt = postedAt.ToUniversalTime();
    }
}
