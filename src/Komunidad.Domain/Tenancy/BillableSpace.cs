namespace Komunidad.Domain.Tenancy;

public enum BillableSpaceKind { Parking, Storage, Other }

public sealed class BillableSpace
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid UnitId { get; private set; }
    public long Sequence { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public BillableSpaceKind Kind { get; private set; }
    public decimal? AreaSqm { get; private set; }
    public string? RateClass { get; private set; }
    public bool Active { get; private set; }

    private BillableSpace() { }

    public BillableSpace(Guid tenantId, Guid unitId, string code, BillableSpaceKind kind, decimal? areaSqm, string? rateClass)
    {
        TenantId = tenantId;
        UnitId = unitId;
        Id = Guid.NewGuid();
        Code = code;
        Update(kind, areaSqm, rateClass, true);
    }

    public void Update(BillableSpaceKind kind, decimal? areaSqm, string? rateClass, bool active)
    {
        Kind = kind;
        AreaSqm = areaSqm;
        RateClass = rateClass;
        Active = active;
    }
}
