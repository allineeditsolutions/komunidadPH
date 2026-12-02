namespace Komunidad.Application.Tenancy;

public sealed record CheckGatePass(string? Credential);
public sealed record RecordGateEntry(Guid PassId, Guid OperationId, string? Credential);
public sealed record RecordGateExit(Guid OperationId);
public enum GateVisitView { Entries, Inside, Exits }
public sealed record GatePassItem(Guid PassId, string VisitorName, string UnitCode, DateTimeOffset StartsAt, DateTimeOffset EndsAt, int EntriesLeft);
public sealed record GateEntryItem(Guid PassId, string VisitorName, string UnitCode, DateTimeOffset EnteredAt, DateTimeOffset? ExitedAt = null);
public sealed record GateEntryPage(DateOnly Date, IReadOnlyList<GateEntryItem> Items, long? NextCursor);
