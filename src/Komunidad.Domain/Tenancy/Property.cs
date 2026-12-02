namespace Komunidad.Domain.Tenancy;

public enum PropertyNodeKind { Phase, Block, Building, Tower, Floor }
public enum PropertyPersonKind { Individual, Corporate }
public enum OccupancyRelation { Owner, CoOwner, Tenant, Household }

public sealed class PropertyNode
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid? ParentId { get; private set; }
    public PropertyNodeKind Kind { get; private set; }
    public string Code { get; private set; } = string.Empty;

    private PropertyNode() { }

    public PropertyNode(Guid tenantId, Guid? parentId, PropertyNodeKind kind, string code)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        ParentId = parentId;
        Kind = kind;
        Code = code;
    }
}

public sealed class PropertyPerson
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public PropertyPersonKind Kind { get; private set; }

    private PropertyPerson() { }

    public PropertyPerson(Guid tenantId, string name, PropertyPersonKind kind)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        Name = name;
        Kind = kind;
    }
}

public sealed class UnitOccupancy
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid PersonId { get; private set; }
    public Guid? ResidentGrantId { get; private set; }
    public OccupancyRelation Relation { get; private set; }
    public DateOnly StartsOn { get; private set; }
    public DateOnly? EndsOn { get; private set; }

    private UnitOccupancy() { }

    public UnitOccupancy(Guid tenantId, Guid unitId, Guid personId, OccupancyRelation relation, DateOnly startsOn, DateOnly? endsOn)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        UnitId = unitId;
        PersonId = personId;
        Relation = relation;
        StartsOn = startsOn;
        EndsOn = endsOn;
    }

    public void EndOn(DateOnly date) => EndsOn = date;
    public void LinkResidentGrant(Guid? grantId) => ResidentGrantId = grantId;
}
