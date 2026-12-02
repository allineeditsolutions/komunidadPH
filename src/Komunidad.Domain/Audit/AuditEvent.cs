namespace Komunidad.Domain.Audit;

public sealed class AuditEvent
{
    public Guid TenantId { get; private set; }
    public long Sequence { get; private set; }
    public string Payload { get; private set; } = string.Empty;
    public string PreviousHash { get; private set; } = string.Empty;
    public string Hash { get; private set; } = string.Empty;
}

public sealed class AuditHead
{
    public Guid TenantId { get; private set; }
    public long Sequence { get; private set; }
    public string Hash { get; private set; } = string.Empty;
}
