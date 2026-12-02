using System.Text.Json.Serialization;
using Komunidad.Application.Identity;

namespace Komunidad.Application.Tenancy;

public sealed record CreateUnitRequest(string Code);
public sealed record CreateUnitGrantRequest(Guid UserId, string Role, DateTimeOffset? EndsAt);
public sealed record UnitItem(Guid Id, long Sequence, string Code);
public sealed record UnitGrantItem(Guid Id, long Sequence, Guid UserId, string Role,
    DateTimeOffset StartsAt, DateTimeOffset? EndsAt, DateTimeOffset? RevokedAt);

public sealed record CreatePropertyNodeRequest(string Kind, string Code, Guid? ParentId);
public sealed record PropertyNodeItem(Guid Id, long Sequence, Guid? ParentId, string Kind, string Code);
public sealed record SetUnitPropertyRequest([property: JsonRequired] Guid? PropertyNodeId, [property: JsonRequired] decimal? AreaSqm);
public sealed record CreateOccupancyRequest(string Relation, DateOnly StartsOn, DateOnly? EndsOn,
    string? Name, string? Kind, Guid? PersonId);
public sealed record EndOccupancyRequest(DateOnly EndsOn);
public sealed record SetUnitBillToRequest([property: JsonRequired] Guid? OccupancyId);
public sealed record LinkResidentGrantRequest([property: JsonRequired] Guid? GrantId);
public sealed record UnitOccupancyItem(Guid Id, long Sequence, Guid PersonId, string Name, string Kind, string Relation,
    DateOnly StartsOn, DateOnly? EndsOn, bool IsActive, Guid? ResidentGrantId = null);
public sealed record UnitPropertyItem(Guid? PropertyNodeId, decimal? AreaSqm, DateOnly AsOf,
    Guid? DesignatedTenantId, UnitOccupancyItem? BillTo, AdministrationPage<UnitOccupancyItem> Occupancies);
public sealed record PropertyImportResult(Guid? ImportId, string ReviewHash, int UnitCount, int OccupancyCount,
    IReadOnlyList<ImportIssue> Issues);
public sealed record SetUnitRateInputsRequest([property: JsonRequired] string? DuesClass, [property: JsonRequired] decimal? ShareWeight);
public sealed record CreateBillableSpaceRequest(string Code, string Kind, decimal? AreaSqm, string? RateClass);
public sealed record UpdateBillableSpaceRequest(string Kind, [property: JsonRequired] decimal? AreaSqm,
    [property: JsonRequired] string? RateClass, [property: JsonRequired] bool Active);
public sealed record BillableSpaceItem(Guid Id, long Sequence, string Code, string Kind, decimal? AreaSqm, string? RateClass, bool Active);
public sealed record UnitRateInputsItem(decimal? AreaSqm, string? DuesClass, decimal? ShareWeight,
    AdministrationPage<BillableSpaceItem> Spaces);
