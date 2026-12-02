using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration(KomunidadDbContext database, AdministrationActor actor, TimeProvider clock,
    SettingsResolver settings)
{
    public async Task<AdministrationPage<UnitItem>> ListAsync(long after, int limit, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var units = await ReadableUnitsAsync(ct);
        var rows = await units.Where(x => x.Sequence > after).OrderBy(x => x.Sequence).Take(limit + 1)
            .Select(x => new UnitItem(x.Id, x.Sequence, x.Code)).ToListAsync(ct);
        return new AdministrationPage<UnitItem>(rows.Take(limit).ToList(), rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task<UnitItem> ReadAsync(Guid unitId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var units = await ReadableUnitsAsync(ct);
        return await units.Where(x => x.Id == unitId).Select(x => new UnitItem(x.Id, x.Sequence, x.Code))
            .SingleOrDefaultAsync(ct) ?? throw MissingUnit();
    }

    public async Task<UnitItem> CreateAsync(CreateUnitRequest request, CancellationToken ct)
    {
        var code = NormalizeCode(request.Code);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        if (await database.Units.AnyAsync(x => x.Code == code, ct))
        {
            throw new AdministrationException("unit.duplicate_code", AdministrationError.Conflict);
        }
        var unit = new Unit(database.CurrentTenantId!.Value, code);
        database.Units.Add(unit);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new UnitItem(unit.Id, unit.Sequence, unit.Code);
    }

    private static string NormalizeCode(string? value)
        => NormalizeUnitCode(value) ?? throw new AdministrationException("unit.invalid_code");

    private static string? NormalizeUnitCode(string? value)
    {
        var code = value?.Trim().ToUpperInvariant();
        if (code is not { Length: > 0 and <= 64 } || !char.IsAsciiLetterOrDigit(code[0]) ||
            code.Any(x => !char.IsAsciiLetterOrDigit(x) && x is not (' ' or '.' or '_' or '-')))
        {
            return null;
        }
        return code;
    }

    public async Task<AdministrationPage<UnitGrantItem>> ListGrantsAsync(Guid unitId, long after, int limit, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireManagementAsync(ct);
        await RequireUnitAsync(unitId, ct);
        var rows = await database.UnitGrants.AsNoTracking().Where(x => x.UnitId == unitId && x.Sequence > after)
            .OrderBy(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        return new AdministrationPage<UnitGrantItem>(rows.Take(limit).Select(ToItem).ToList(),
            rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task<UnitGrantItem> GrantAsync(Guid unitId, CreateUnitGrantRequest request, CancellationToken ct)
    {
        var role = AdministrationGuard.ParseRole(request.Role);
        if (!RolePermissions.UsesUnitGrant(role)) { throw new AdministrationException("unit.invalid_grant_role"); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var roles = await RequireManagementAsync(ct);
        if (request.UserId == actor.UserId || !roles.Any(x => RolePermissions.CanAssign(x, role))) { throw Denied(); }
        await RequireUnitAsync(unitId, ct);
        var now = clock.GetUtcNow();
        var membership = await database.Memberships.AsNoTracking().SingleOrDefaultAsync(x =>
            x.UserId == request.UserId && x.Role == role && !x.IsRevoked && x.StartsAt <= now &&
            (x.EndsAt == null || x.EndsAt > now), ct);
        if (membership is null)
        {
            throw new AdministrationException("unit.membership_required", AdministrationError.Conflict);
        }
        var endsAt = request.EndsAt ?? (role == AssociationRole.Owner ? membership.EndsAt : null);
        if ((role != AssociationRole.Owner && endsAt is null) || endsAt <= now || endsAt == DateTimeOffset.MaxValue ||
            (membership.EndsAt is not null && (endsAt is null || endsAt > membership.EndsAt)))
        {
            throw new AdministrationException("unit.invalid_grant_end");
        }
        if (await database.UnitGrants.AnyAsync(x => x.UnitId == unitId && x.UserId == request.UserId && x.Role == role &&
            x.RevokedAt == null && (x.EndsAt == null || x.EndsAt > now), ct))
        {
            throw new AdministrationException("unit.grant_exists", AdministrationError.Conflict);
        }
        var grant = new UnitGrant(database.CurrentTenantId!.Value, unitId, request.UserId, role, now, endsAt);
        database.UnitGrants.Add(grant);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToItem(grant);
    }

    public async Task RevokeAsync(Guid unitId, Guid grantId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var roles = await RequireManagementAsync(ct);
        var grant = await database.UnitGrants.SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == grantId, ct)
            ?? throw MissingUnit();
        if (!roles.Any(x => RolePermissions.CanAssign(x, grant.Role))) { throw Denied(); }
        grant.Revoke(clock.GetUtcNow());
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<IQueryable<Unit>> ReadableUnitsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var userId = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, userId, now, ct);
        if (!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) { throw Denied(); }
        var grantingRoles = await settings.GrantingRolesAsync(roles, RolePermissions.UnitRead, now, ct);
        if (grantingRoles.Count == 0) { throw Denied(); }
        var units = database.Units.AsNoTracking();
        if (roles.Any(x => RolePermissions.Grants(x, RolePermissions.TenantManage))) { return units; }
        var grantRoles = grantingRoles.Where(RolePermissions.UsesUnitGrant).ToList();
        return units.Where(unit => database.UnitGrants.Any(grant => grant.TenantId == unit.TenantId &&
            grant.UnitId == unit.Id && grant.UserId == userId && grantRoles.Contains(grant.Role) &&
            grant.RevokedAt == null && grant.StartsAt <= now && (grant.EndsAt == null || grant.EndsAt > now)));
    }

    private async Task<List<AssociationRole>> RequireManagementAsync(CancellationToken ct)
    {
        if (actor.UserId is null || !actor.CompletedMfa) { throw Denied(); }
        var roles = await AdministrationGuard.ActiveRolesAsync(database, actor.UserId.Value, clock.GetUtcNow(), ct);
        if (!roles.Any(x => RolePermissions.Grants(x, RolePermissions.TenantManage))) { throw Denied(); }
        return roles;
    }

    private async Task RequireUnitAsync(Guid unitId, CancellationToken ct)
    {
        if (!await database.Units.AnyAsync(x => x.Id == unitId, ct)) { throw MissingUnit(); }
    }

    private static UnitGrantItem ToItem(UnitGrant grant) => new(grant.Id, grant.Sequence, grant.UserId,
        grant.Role.ToString(), grant.StartsAt, grant.EndsAt, grant.RevokedAt);
    private static AdministrationException Denied() => new("unit.access_denied", AdministrationError.Forbidden);
    private static AdministrationException MissingUnit() => new("unit.not_found", AdministrationError.NotFound);
}
