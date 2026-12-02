namespace Komunidad.Domain.Tenancy;

public sealed class PenaltyCredit
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid PenaltyEntryId { get; private set; }
    public Guid UnitId { get; private set; }
    public long AmountCentavos { get; private set; }
    public DateOnly EffectiveOn { get; private set; }
    public Guid PostedBy { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public bool IsWaiver { get; private set; }

    private PenaltyCredit() { }

    public PenaltyCredit(PenaltyEntry entry, Guid user, DateTimeOffset now, DateOnly effectiveOn, string reason, bool isWaiver)
    {
        TenantId = entry.TenantId;
        Id = Guid.NewGuid();
        PenaltyEntryId = entry.Id;
        UnitId = entry.UnitId;
        AmountCentavos = -entry.AmountCentavos;
        EffectiveOn = effectiveOn;
        PostedBy = user;
        PostedAt = now;
        Reason = reason;
        IsWaiver = isWaiver;
    }
}
