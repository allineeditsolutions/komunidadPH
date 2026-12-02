namespace Komunidad.Domain.Tenancy;

public sealed class StatementEmailAttempt
{
    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }
    public Guid RecipientId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public bool? Submitted { get; private set; }

    private StatementEmailAttempt() { }

    public StatementEmailAttempt(Guid tenantId, Guid runId, Guid recipientId, Guid requestedBy, DateTimeOffset requestedAt)
        => (TenantId, RunId, RecipientId, RequestedBy, RequestedAt) = (tenantId, runId, recipientId, requestedBy, requestedAt);

    public void Complete(bool submitted) => Submitted = submitted;
}
