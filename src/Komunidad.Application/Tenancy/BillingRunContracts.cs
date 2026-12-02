using System.Text.Json.Serialization;

namespace Komunidad.Application.Tenancy;

public sealed record PostBillingRunRequest([property: JsonRequired] DateOnly DueOn, string ReviewHash);
public sealed record BillingRunItem(Guid Id, DateOnly Period, DateOnly DueOn, Guid SettingsSnapshotId,
    DateTimeOffset PostedAt, int UnitCount, int EntryCount, long TotalCentavos, bool Scheduled);
public enum ScheduledBillingOutcome { Skipped, AlreadyPosted, Blocked, Posted }
public sealed record BillingRunReview(DateOnly Period, DateOnly DueOn, string? ReviewHash, BillingRunItem? PostedRun,
    int EntryCount, int BlockedUnitCount, long? TotalCentavos, IReadOnlyList<DuesPreviewUnit> Units);
