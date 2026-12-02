namespace Komunidad.Application.Tenancy;

public sealed record FinanceExceptionItem(long Sequence, DateTimeOffset RecordedAt, string Category, string Kind,
    string? UnitCode, long? AmountCentavos, string? SettingKey, DateTimeOffset? EffectiveAt);
public sealed record FinanceExceptionPage(IReadOnlyList<FinanceExceptionItem> Items, long? NextCursor, long Through);
