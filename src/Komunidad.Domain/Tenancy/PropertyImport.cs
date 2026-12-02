namespace Komunidad.Domain.Tenancy;

public sealed class PropertyImport
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public string SourceHash { get; private set; } = string.Empty;
    public int UnitCount { get; private set; }
    public int OccupancyCount { get; private set; }
    public Guid ImportedBy { get; private set; }
    public DateTimeOffset ImportedAt { get; private set; }

    private PropertyImport() { }

    public PropertyImport(Guid tenantId, string sourceHash, int unitCount, int occupancyCount, Guid importedBy, DateTimeOffset importedAt)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        SourceHash = sourceHash;
        UnitCount = unitCount;
        OccupancyCount = occupancyCount;
        ImportedBy = importedBy;
        ImportedAt = importedAt.ToUniversalTime();
    }
}
