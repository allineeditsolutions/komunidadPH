using System.Text.Json.Serialization;

namespace Komunidad.Application.Tenancy;

public sealed record ImportIssue(int Row, string Code, string? Sheet = null);
public sealed record OpeningBalanceImportResult(Guid? ImportId, int RowCount, long TotalCentavos, IReadOnlyList<ImportIssue> Issues);
public sealed record OpeningBalanceItem(Guid Id, long Sequence, Guid UnitId, string UnitCode, Guid ImportId, int SourceRow,
    long AmountCentavos, DateOnly AsOf, string Status, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? FlagReason);
public sealed record OpeningBalanceDecision([property: JsonRequired] bool Approved, string? Reason);
