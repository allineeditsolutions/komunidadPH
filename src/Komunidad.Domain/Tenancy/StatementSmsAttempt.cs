namespace Komunidad.Domain.Tenancy;

public sealed class StatementSmsAttempt
{
    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }
    public Guid RecipientId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public string? Outcome { get; private set; }

    private StatementSmsAttempt() { }

    public StatementSmsAttempt(Guid tenantId, Guid runId, Guid recipientId, Guid requestedBy, DateTimeOffset requestedAt) =>
        (TenantId, RunId, RecipientId, RequestedBy, RequestedAt) = (tenantId, runId, recipientId, requestedBy, requestedAt);

    public void Complete(bool? submitted) => Outcome ??= submitted switch { true => "Submitted", false => "Unconfirmed", null => "Skipped" };
}
