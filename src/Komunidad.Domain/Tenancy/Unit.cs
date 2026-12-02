using Komunidad.Domain.Identity;

namespace Komunidad.Domain.Tenancy;

public sealed class Unit
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public Guid? PropertyNodeId { get; private set; }
    public decimal? AreaSqm { get; private set; }
    public string? DuesClass { get; private set; }
    public decimal? ShareWeight { get; private set; }
    public Guid? BillToOccupancyId { get; private set; }

    private Unit() { }

    public Unit(Guid tenantId, string code)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        Code = code;
    }

    public void SetProperty(Guid? nodeId, decimal? areaSqm)
    {
        PropertyNodeId = nodeId;
        AreaSqm = areaSqm;
    }

    public void SetBillTo(Guid? occupancyId) => BillToOccupancyId = occupancyId;

    public void SetRateInputs(string? duesClass, decimal? shareWeight)
    {
        DuesClass = duesClass;
        ShareWeight = shareWeight;
    }
}

public sealed class UnitGrant
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid UserId { get; private set; }
    public AssociationRole Role { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset? EndsAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    private UnitGrant() { }

    public UnitGrant(Guid tenantId, Guid unitId, Guid userId, AssociationRole role, DateTimeOffset now, DateTimeOffset? endsAt)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        UnitId = unitId;
        UserId = userId;
        Role = role;
        StartsAt = now.ToUniversalTime();
        EndsAt = endsAt?.ToUniversalTime();
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now.ToUniversalTime();
}
