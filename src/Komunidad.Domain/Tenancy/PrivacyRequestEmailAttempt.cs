namespace Komunidad.Domain.Tenancy;

public sealed class PrivacyRequestEmailAttempt
{
    public Guid TenantId { get; private set; }
    public Guid RequestId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public bool? Submitted { get; private set; }

    private PrivacyRequestEmailAttempt() { }

    public PrivacyRequestEmailAttempt(Guid tenantId, Guid requestId, Guid officer, DateTimeOffset now)
        => (TenantId, RequestId, RequestedBy, RequestedAt) = (tenantId, requestId, officer, now);

    public void Complete(bool submitted) => Submitted = submitted;
}
