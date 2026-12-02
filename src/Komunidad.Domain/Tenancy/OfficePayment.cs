namespace Komunidad.Domain.Tenancy;

public sealed class OfficePayment
{
    public const long MaxCentavos = 9_000_000_000_000;

    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid UnitId { get; private set; }
    public long AmountCentavos { get; private set; }
    public string Method { get; private set; } = string.Empty;
    public string? InvoiceNumber { get; private set; }
    public DateOnly ReceivedOn { get; private set; }
    public Guid PostedBy { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }

    private OfficePayment() { }

    public OfficePayment(Guid id, Unit unit, long amountCentavos, string method, string? invoiceNumber,
        Guid postedBy, DateTimeOffset postedAt)
    {
        Id = id;
        TenantId = unit.TenantId;
        UnitId = unit.Id;
        AmountCentavos = amountCentavos;
        Method = method;
        InvoiceNumber = invoiceNumber;
        PostedBy = postedBy;
        PostedAt = postedAt.ToUniversalTime();
        ReceivedOn = DateOnly.FromDateTime(PostedAt.ToOffset(TimeSpan.FromHours(8)).DateTime);
    }
}
