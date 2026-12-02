using Komunidad.Domain.Identity;

namespace Komunidad.Domain.Tenancy;

public sealed class ComplianceDeadline
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public string Title { get; private set; } = "";
    public string Source { get; private set; } = "";
    public string Responsible { get; private set; } = "";
    public DateOnly DueOn { get; private set; }
    public int ReminderDays { get; private set; }
    public AssociationRole? ReminderRole { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Revision { get; private set; }

    private ComplianceDeadline() { }

    public ComplianceDeadline(Guid tenantId, Guid id, string title, string source, string responsible,
        DateOnly dueOn, int reminderDays, AssociationRole? reminderRole, DateTimeOffset now)
    {
        TenantId = tenantId;
        Id = id;
        SetDetails(title, source, responsible, dueOn, reminderDays, reminderRole, false, now);
    }

    public void SetDetails(string title, string source, string responsible, DateOnly dueOn, int reminderDays,
        AssociationRole? reminderRole, bool completed, DateTimeOffset now)
    {
        Title = title;
        Source = source;
        Responsible = responsible;
        DueOn = dueOn;
        ReminderDays = reminderDays;
        ReminderRole = reminderRole;
        CompletedAt = completed ? CompletedAt ?? now : null;
        UpdatedAt = now;
        Revision++;
    }
}
