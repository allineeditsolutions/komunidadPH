namespace Komunidad.Application.Tenancy;

public sealed record CreateVisitorPass(Guid Id, Guid UnitId, string? VisitorName, DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed record VisitorPassUnit(Guid Id, string Code);
public sealed record VisitorPassItem(Guid Id, Guid UnitId, string UnitCode, string VisitorName, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt, DateTimeOffset? RevokedAt, string? Code, DateTimeOffset? EnteredAt = null, DateTimeOffset? ExitedAt = null);
public sealed record VisitorPassPage(IReadOnlyList<VisitorPassUnit> Units, IReadOnlyList<VisitorPassItem> Items, long? NextCursor);
public sealed record CreatedVisitorPass(string? Token);
