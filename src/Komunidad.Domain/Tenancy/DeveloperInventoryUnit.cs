namespace Komunidad.Domain.Tenancy;

public sealed class DeveloperInventoryUnit(Guid tenantId, Guid unitId, DateOnly startsOn, DateOnly? soldOn)
{
    public Guid TenantId { get; private set; } = tenantId;
    public Guid UnitId { get; private set; } = unitId;
    public DateOnly StartsOn { get; private set; } = startsOn;
    public DateOnly? SoldOn { get; private set; } = soldOn;

    public void RecordSale(DateOnly date) => SoldOn = date;
}

public sealed class DeveloperDuesAllocation
{
    public Guid TenantId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid ChargeId { get; private set; }
    public long AmountCentavos { get; private set; }

    private DeveloperDuesAllocation() { }

    public DeveloperDuesAllocation(OfficePayment payment, Guid chargeId, long amountCentavos)
    {
        TenantId = payment.TenantId;
        UnitId = payment.UnitId;
        PaymentId = payment.Id;
        ChargeId = chargeId;
        AmountCentavos = amountCentavos;
    }
}
