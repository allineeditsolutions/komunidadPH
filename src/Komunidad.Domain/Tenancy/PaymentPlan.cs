namespace Komunidad.Domain.Tenancy;

public sealed class PaymentPlan
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid OwnerGrantId { get; private set; }
    public Guid OwnerId { get; private set; }
    public long Sequence { get; private set; }
    public long TotalCentavos { get; private set; }
    public int Months { get; private set; }
    public DateOnly FirstDueOn { get; private set; }
    public Guid OfferedBy { get; private set; }
    public DateTimeOffset OfferedAt { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public Guid? WithdrawnBy { get; private set; }
    public DateTimeOffset? WithdrawnAt { get; private set; }

    private PaymentPlan() { }

    public PaymentPlan(Guid id, UnitGrant owner, long totalCentavos, int months, DateOnly firstDueOn,
        Guid offeredBy, DateTimeOffset offeredAt)
    {
        Id = id;
        TenantId = owner.TenantId;
        UnitId = owner.UnitId;
        OwnerGrantId = owner.Id;
        OwnerId = owner.UserId;
        TotalCentavos = totalCentavos;
        Months = months;
        FirstDueOn = firstDueOn;
        OfferedBy = offeredBy;
        OfferedAt = offeredAt;
    }

    public void Accept(DateTimeOffset now) => AcceptedAt = now;

    public void Withdraw(Guid reviewer, DateTimeOffset now)
    {
        WithdrawnBy = reviewer;
        WithdrawnAt = now;
    }
}
