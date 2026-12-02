namespace Komunidad.Domain.Tenancy;

public sealed class AnnualBudget
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public int Year { get; private set; }
    public string Lines { get; private set; } = "[]";
    public Guid ProposedBy { get; private set; }
    public DateTimeOffset ProposedAt { get; private set; }
    public bool? Approved { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public byte[]? Resolution { get; private set; }
    public string? ResolutionSha256 { get; private set; }
    public string? DeclineReason { get; private set; }

    private AnnualBudget() { }

    public AnnualBudget(Guid tenantId, Guid id, int year, string lines, Guid user, DateTimeOffset now)
    {
        TenantId = tenantId;
        Id = id;
        Year = year;
        Lines = lines;
        ProposedBy = user;
        ProposedAt = now;
    }

    public void Decide(Guid user, DateTimeOffset now, byte[]? resolution, string? sha256, string? reason)
    {
        Approved = resolution is not null;
        DecidedBy = user;
        DecidedAt = now;
        Resolution = resolution;
        ResolutionSha256 = sha256;
        DeclineReason = reason;
    }
}
