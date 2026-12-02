namespace Komunidad.Domain.Tenancy;

public enum ReadinessRequirement
{
    ReconciledRecords, Registration, Bylaws, UnsoldDues, Election, Banking, OpenWork, CommonAreas, VendorContracts
}

public sealed class DeveloperReadinessItem(Guid tenantId, ReadinessRequirement requirement)
{
    public Guid TenantId { get; private set; } = tenantId;
    public ReadinessRequirement Requirement { get; private set; } = requirement;
    public bool Completed { get; private set; }
    public string? Evidence { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Revision { get; private set; }

    public void Update(bool completed, string? evidence, DateTimeOffset now)
    {
        Completed = completed;
        Evidence = evidence;
        UpdatedAt = now;
        Revision++;
    }
}
