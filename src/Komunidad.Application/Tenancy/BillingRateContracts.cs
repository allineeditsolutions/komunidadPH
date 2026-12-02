using System.Text.Json.Serialization;
using Komunidad.Application.Identity;

namespace Komunidad.Application.Tenancy;

public sealed record ProposeBillingRateRequest(string Target, string Basis, string? RateClass,
    [property: JsonRequired] long AmountCentavos, [property: JsonRequired] DateOnly EffectiveFrom);
public sealed record BillingRateItem(Guid Id, long Sequence, string Target, string Basis, string? RateClass, long AmountCentavos,
    DateOnly EffectiveFrom, string Status, bool CanDecide, string? ResolutionSha256);
public sealed record BillingRatePage(DateOnly Today, AdministrationPage<BillingRateItem> Rates);
public sealed record DuesPreviewLine(Guid? SpaceId, string Code, string Target, string? RateClass, Guid? RateId, string? Basis,
    long? RateCentavos, decimal? Quantity, long? AmountCentavos, string? Issue);
public sealed record DuesPreviewUnit(Guid UnitId, long Sequence, string Code, IReadOnlyList<DuesPreviewLine> Lines, long? TotalCentavos, string? Issue,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool DeveloperLiable = false);
public sealed record DuesPreview(DateOnly AsOf, AdministrationPage<DuesPreviewUnit> Units);
