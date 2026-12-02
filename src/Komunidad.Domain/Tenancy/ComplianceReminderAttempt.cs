namespace Komunidad.Domain.Tenancy;

public sealed class ComplianceReminderAttempt
{
    public Guid TenantId { get; private set; }
    public Guid DeadlineId { get; private set; }
    public DateOnly DueOn { get; private set; }
    public Guid RecipientId { get; private set; }
    public DateTimeOffset ClaimedAt { get; private set; }
    public bool? Submitted { get; private set; }

    private ComplianceReminderAttempt() { }

    public ComplianceReminderAttempt(Guid tenantId, Guid deadlineId, DateOnly dueOn, Guid recipientId, DateTimeOffset claimedAt)
    {
        TenantId = tenantId;
        DeadlineId = deadlineId;
        DueOn = dueOn;
        RecipientId = recipientId;
        ClaimedAt = claimedAt;
    }
}
