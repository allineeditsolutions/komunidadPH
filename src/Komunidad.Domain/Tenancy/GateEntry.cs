namespace Komunidad.Domain.Tenancy;

public sealed class GateEntry
{
    public Guid TenantId { get; private set; }
    public Guid PassId { get; private set; }
    public Guid OperationId { get; private set; }
    public Guid GuardId { get; private set; }
    public long Sequence { get; private set; }
    public DateTimeOffset EnteredAt { get; private set; }

    private GateEntry() { }

    public GateEntry(Guid tenantId, Guid passId, Guid operationId, Guid guardId, DateTimeOffset enteredAt)
        => (TenantId, PassId, OperationId, GuardId, EnteredAt) = (tenantId, passId, operationId, guardId, enteredAt);
}
