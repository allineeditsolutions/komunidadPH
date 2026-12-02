using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    private DateOnly PropertyToday => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8)).DateTime);

    public async Task<AdministrationPage<PropertyNodeItem>> ListPropertyNodesAsync(long after, int limit, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireManagementAsync(ct);
        var rows = await database.PropertyNodes.AsNoTracking().Where(x => x.Sequence > after)
            .OrderBy(x => x.Sequence).Take(limit + 1)
            .Select(x => new PropertyNodeItem(x.Id, x.Sequence, x.ParentId, x.Kind.ToString(), x.Code)).ToListAsync(ct);
        return new AdministrationPage<PropertyNodeItem>(rows.Take(limit).ToList(), rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task<PropertyNodeItem> CreatePropertyNodeAsync(CreatePropertyNodeRequest request, CancellationToken ct)
    {
        var kind = ParsePropertyEnum<PropertyNodeKind>(request.Kind);
        var code = NormalizeCode(request.Code);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        var type = await database.Associations.Select(x => x.Type).SingleAsync(ct);
        var parentKind = request.ParentId is { } parentId
            ? (await database.PropertyNodes.SingleOrDefaultAsync(x => x.Id == parentId, ct)
                ?? throw new AdministrationException("unit.invalid_property_parent")).Kind : (PropertyNodeKind?)null;
        var valid = type == AssociationType.Hoa ? (kind, parentKind) switch
        {
            (PropertyNodeKind.Phase, null) or (PropertyNodeKind.Block, null or PropertyNodeKind.Phase) => true,
            _ => false,
        } : (kind, parentKind) switch
        {
            (PropertyNodeKind.Building, null) or (PropertyNodeKind.Tower, null or PropertyNodeKind.Building)
                or (PropertyNodeKind.Floor, PropertyNodeKind.Building or PropertyNodeKind.Tower) => true,
            _ => false,
        };
        if (!valid) { throw new AdministrationException("unit.invalid_property_parent"); }
        if (await database.PropertyNodes.AnyAsync(x => x.ParentId == request.ParentId && x.Kind == kind && x.Code == code, ct))
        {
            throw new AdministrationException("unit.duplicate_property_node", AdministrationError.Conflict);
        }
        var node = new PropertyNode(database.CurrentTenantId!.Value, request.ParentId, kind, code);
        database.PropertyNodes.Add(node);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new PropertyNodeItem(node.Id, node.Sequence, node.ParentId, node.Kind.ToString(), node.Code);
    }

    public async Task<UnitPropertyItem> ReadPropertyAsync(Guid unitId, long after, int limit, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireManagementAsync(ct);
        var unit = await FindUnitAsync(unitId, ct);
        var today = PropertyToday;
        var occupancies = from occupancy in database.UnitOccupancies.AsNoTracking()
                          join person in database.PropertyPeople.AsNoTracking()
                              on new { occupancy.TenantId, occupancy.PersonId } equals new { person.TenantId, PersonId = person.Id }
                          where occupancy.UnitId == unitId
                          select new
                          {
                              Occupancy = occupancy, Person = person,
                              Active = occupancy.StartsOn <= today && (occupancy.EndsOn == null || occupancy.EndsOn > today)
                          };
        var recipient = await occupancies.Where(x => x.Active &&
                (x.Occupancy.Id == unit.BillToOccupancyId || x.Occupancy.Relation == OccupancyRelation.Owner))
            .OrderByDescending(x => x.Occupancy.Id == unit.BillToOccupancyId).FirstOrDefaultAsync(ct);
        var rows = await occupancies.Where(x => x.Occupancy.Sequence > after).OrderBy(x => x.Occupancy.Sequence)
            .Take(limit + 1).ToListAsync(ct);
        return new UnitPropertyItem(unit.PropertyNodeId, unit.AreaSqm, today, unit.BillToOccupancyId,
            recipient is null ? null : OccupancyItem(recipient.Occupancy, recipient.Person, recipient.Active),
            new AdministrationPage<UnitOccupancyItem>(rows.Take(limit).Select(x => OccupancyItem(x.Occupancy, x.Person, x.Active)).ToList(),
                rows.Count > limit ? rows[limit - 1].Occupancy.Sequence : null));
    }

    public async Task SetPropertyAsync(Guid unitId, SetUnitPropertyRequest request, CancellationToken ct)
    {
        if (request.AreaSqm is { } area && !IsValidUnitArea(area))
        {
            throw new AdministrationException("unit.invalid_area");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        var unit = await FindUnitAsync(unitId, ct);
        if (request.PropertyNodeId is { } nodeId &&
            !await database.PropertyNodes.AnyAsync(x => x.Id == nodeId && (x.Kind == PropertyNodeKind.Block || x.Kind == PropertyNodeKind.Floor), ct))
        {
            throw new AdministrationException("unit.invalid_property_location");
        }
        unit.SetProperty(request.PropertyNodeId, request.AreaSqm);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<UnitOccupancyItem> CreateOccupancyAsync(Guid unitId, CreateOccupancyRequest request, CancellationToken ct)
    {
        var relation = ParsePropertyEnum<OccupancyRelation>(request.Relation);
        if (!IsValidOccupancyTerm(relation, request.StartsOn, request.EndsOn))
        {
            throw new AdministrationException("unit.invalid_occupancy_dates");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        await RequireUnitAsync(unitId, ct);
        var person = request.PersonId is { } personId
            ? await database.PropertyPeople.SingleOrDefaultAsync(x => x.Id == personId, ct)
                ?? throw new AdministrationException("unit.invalid_property_person")
            : CreatePerson(request.Name, request.Kind);

        if (await database.UnitOccupancies.AnyAsync(x => x.UnitId == unitId &&
            ((x.Relation == OccupancyRelation.Owner && relation == OccupancyRelation.Owner) ||
                (x.PersonId == person.Id && x.Relation == relation)) &&
            (request.EndsOn == null || x.StartsOn < request.EndsOn) &&
            (x.EndsOn == null || x.EndsOn > request.StartsOn), ct))
        {
            throw new AdministrationException("unit.occupancy_overlap", AdministrationError.Conflict);
        }
        var occupancy = new UnitOccupancy(database.CurrentTenantId!.Value, unitId, person.Id, relation, request.StartsOn, request.EndsOn);
        database.UnitOccupancies.Add(occupancy);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var today = PropertyToday;
        return OccupancyItem(occupancy, person, occupancy.StartsOn <= today && (occupancy.EndsOn is null || occupancy.EndsOn > today));
    }

    public async Task EndOccupancyAsync(Guid unitId, Guid occupancyId, EndOccupancyRequest request, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        var occupancy = await database.UnitOccupancies.SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == occupancyId, ct)
            ?? throw MissingUnit();
        if (request.EndsOn <= occupancy.StartsOn || request.EndsOn < PropertyToday ||
            request.EndsOn == DateOnly.MaxValue || request.EndsOn > occupancy.EndsOn)
        {
            throw new AdministrationException("unit.invalid_occupancy_dates");
        }
        occupancy.EndOn(request.EndsOn);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task SetBillToAsync(Guid unitId, SetUnitBillToRequest request, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        var unit = await FindUnitAsync(unitId, ct);
        var today = PropertyToday;
        if (request.OccupancyId is { } id && !await database.UnitOccupancies.AnyAsync(x =>
            x.UnitId == unitId && x.Id == id && x.Relation == OccupancyRelation.Tenant &&
            x.StartsOn <= today && x.EndsOn > today, ct))
        {
            throw new AdministrationException("unit.invalid_bill_to");
        }
        unit.SetBillTo(request.OccupancyId);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private PropertyPerson CreatePerson(string? name, string? kind)
    {
        name = name?.Trim();
        if (name is null || !IsValidPropertyName(name))
        {
            throw new AdministrationException("unit.invalid_property_person");
        }
        var person = new PropertyPerson(database.CurrentTenantId!.Value, name, ParsePropertyEnum<PropertyPersonKind>(kind));
        database.PropertyPeople.Add(person);
        return person;
    }

    public async Task LinkResidentGrantAsync(Guid unitId, Guid occupancyId, LinkResidentGrantRequest request, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var roles = await RequireManagementAsync(ct);
        if (!roles.Any(role => RolePermissions.CanAssign(role, AssociationRole.Resident))) { throw Denied(); }
        var occupancy = await database.UnitOccupancies.SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == occupancyId, ct)
            ?? throw MissingUnit();
        var now = clock.GetUtcNow();
        if (occupancy.Relation != OccupancyRelation.Tenant || (request.GrantId is { } grantId &&
            (occupancy.EndsOn <= PropertyToday || !await database.UnitGrants.AnyAsync(grant => grant.UnitId == unitId &&
                grant.Id == grantId && grant.Role == AssociationRole.Resident && grant.RevokedAt == null &&
                grant.StartsAt <= now && grant.EndsAt > now &&
                database.Memberships.Any(member => member.UserId == grant.UserId && member.Role == AssociationRole.Resident &&
                    !member.IsRevoked && member.StartsAt <= now && (member.EndsAt == null || member.EndsAt > now)), ct))))
        {
            throw new AdministrationException("unit.invalid_resident_access");
        }
        occupancy.LinkResidentGrant(request.GrantId);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Unit> FindUnitAsync(Guid unitId, CancellationToken ct)
        => await database.Units.SingleOrDefaultAsync(x => x.Id == unitId, ct) ?? throw MissingUnit();

    private static T ParsePropertyEnum<T>(string? value) where T : struct, Enum
        => TryParsePropertyEnum<T>(value, out var parsed)
            ? parsed : throw new AdministrationException("unit.invalid_property_kind");

    private static bool TryParsePropertyEnum<T>(string? value, out T result) where T : struct, Enum
        => Enum.TryParse(value, out result) && Enum.IsDefined(result) && value == result.ToString();

    private static bool IsValidUnitArea(decimal area) => area > 0 && area < 10_000_000_000m && decimal.Round(area, 2) == area;

    private static bool IsValidPropertyName(string name) => name.Length is > 0 and <= 160 && !name.Any(char.IsControl);

    private static bool IsValidOccupancyTerm(OccupancyRelation relation, DateOnly start, DateOnly? end)
        => start != DateOnly.MinValue && start != DateOnly.MaxValue &&
           (end is null ? relation != OccupancyRelation.Tenant : end > start && end != DateOnly.MaxValue);

    private static UnitOccupancyItem OccupancyItem(UnitOccupancy occupancy, PropertyPerson person, bool active)
        => new(occupancy.Id, occupancy.Sequence, person.Id, person.Name, person.Kind.ToString(), occupancy.Relation.ToString(),
            occupancy.StartsOn, occupancy.EndsOn, active, occupancy.ResidentGrantId);
}
