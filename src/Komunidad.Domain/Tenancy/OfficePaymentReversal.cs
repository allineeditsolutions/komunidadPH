namespace Komunidad.Domain.Tenancy;

public sealed class OfficePaymentReversal
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid PaymentId { get; private set; }
    public long AmountCentavos { get; private set; }
    public DateOnly EffectiveOn { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid PostedBy { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }

    private OfficePaymentReversal() { }

    public OfficePaymentReversal(OfficePayment payment, string reason, Guid postedBy, DateTimeOffset postedAt)
    {
        TenantId = payment.TenantId;
        Id = Guid.NewGuid();
        UnitId = payment.UnitId;
        PaymentId = payment.Id;
        AmountCentavos = payment.AmountCentavos;
        Reason = reason;
        PostedBy = postedBy;
        PostedAt = postedAt.ToUniversalTime();
        EffectiveOn = DateOnly.FromDateTime(PostedAt.ToOffset(TimeSpan.FromHours(8)).DateTime);
    }
}
