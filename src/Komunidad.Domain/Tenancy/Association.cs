namespace Komunidad.Domain.Tenancy;

public enum AssociationType
{
    Hoa,
    Condominium
}

public sealed class Association
{
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public AssociationType Type { get; private set; }

    private Association() { }

    public Association(Guid tenantId, string name, AssociationType type)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A tenant identifier is required.", nameof(tenantId));
        }

        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        TenantId = tenantId;
        Rename(name);
        Type = type;
    }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Trim().Length > 200) { throw new ArgumentException("Association names cannot exceed 200 characters.", nameof(name)); }
        Name = name.Trim();
    }
}
