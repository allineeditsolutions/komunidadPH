namespace Komunidad.Domain.Tenancy;

public sealed class BillingContact
{
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string? VerifiedEmail { get; private set; }
    public string? PendingEmail { get; private set; }
    public string? CodeHash { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }

    private BillingContact() { }
    public BillingContact(Guid tenantId, Guid userId) => (TenantId, UserId) = (tenantId, userId);

    public void RequestVerification(string encryptedEmail, string hash, DateTimeOffset expiresAt)
        => (PendingEmail, CodeHash, ExpiresAt) = (encryptedEmail, hash, expiresAt);

    public void Confirm()
    {
        VerifiedEmail = PendingEmail;
        (PendingEmail, CodeHash, ExpiresAt) = (null, null, null);
    }

    public void Remove() => (VerifiedEmail, PendingEmail, CodeHash, ExpiresAt) = (null, null, null, null);
}

public sealed class DepositDecisionEmail
{
    public Guid TenantId { get; private set; }
    public Guid DepositId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public bool? Submitted { get; private set; }

    private DepositDecisionEmail() { }
    public DepositDecisionEmail(Guid tenantId, Guid depositId, Guid requestedBy, DateTimeOffset requestedAt)
        => (TenantId, DepositId, RequestedBy, RequestedAt) = (tenantId, depositId, requestedBy, requestedAt);

    public void Complete(bool submitted) => Submitted = submitted;
}
