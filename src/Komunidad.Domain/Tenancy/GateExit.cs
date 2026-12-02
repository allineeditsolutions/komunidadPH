namespace Komunidad.Domain.Tenancy;

public sealed class GateExit
{
    public Guid TenantId { get; private set; }
    public Guid PassId { get; private set; }
    public Guid OperationId { get; private set; }
    public Guid GuardId { get; private set; }
    public long Sequence { get; private set; }
    public DateTimeOffset ExitedAt { get; private set; }

    private GateExit() { }

    public GateExit(Guid tenantId, Guid passId, Guid operationId, Guid guardId, DateTimeOffset exitedAt)
        => (TenantId, PassId, OperationId, GuardId, ExitedAt) = (tenantId, passId, operationId, guardId, exitedAt);
}
