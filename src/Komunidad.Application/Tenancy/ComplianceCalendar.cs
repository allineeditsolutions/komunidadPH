namespace Komunidad.Application.Tenancy;

public sealed record ComplianceItem(Guid Id, string Title, string Source, string Responsible, DateOnly DueOn,
    int ReminderDays, DateTimeOffset? CompletedAt, int Revision, string Status, string? ReminderRole);

public sealed record ComplianceCalendar(DateOnly AsOf, IReadOnlyList<ComplianceItem> Items);

public sealed record SaveComplianceDeadline(Guid Id, string? Title, string? Source, string? Responsible,
    DateOnly DueOn, int ReminderDays, bool Completed, int Revision, string? ReminderRole = null);
