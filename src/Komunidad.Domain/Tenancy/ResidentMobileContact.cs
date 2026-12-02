namespace Komunidad.Domain.Tenancy;

public sealed class ResidentMobileContact
{
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string? VerifiedNumber { get; private set; }
    public string? PendingNumber { get; private set; }
    public string? ProtectedCodeHash { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public DateTimeOffset LastRequestedAt { get; private set; }
    public int FailedAttempts { get; private set; }
    public bool StatementSmsEnabled { get; private set; }

    private ResidentMobileContact() { }

    public ResidentMobileContact(Guid tenantId, Guid userId) => (TenantId, UserId) = (tenantId, userId);

    public void RequestVerification(string pending, string protectedHash, DateTimeOffset now)
    {
        (PendingNumber, ProtectedCodeHash, ExpiresAt, LastRequestedAt, FailedAttempts) =
            (pending, protectedHash, now.AddMinutes(10), now, 0);
    }

    public void RecordFailedAttempt()
    {
        FailedAttempts++;
        if (FailedAttempts >= 5) { CancelPending(); }
    }

    public void Confirm()
    {
        VerifiedNumber = PendingNumber;
        StatementSmsEnabled = false;
        CancelPending();
    }

    public void Remove()
    {
        VerifiedNumber = null;
        StatementSmsEnabled = false;
        CancelPending();
    }

    public void CancelPending() => (PendingNumber, ProtectedCodeHash, ExpiresAt, FailedAttempts) = (null, null, null, 0);

    public void SetStatementSms(bool enabled) => StatementSmsEnabled = enabled;
}
