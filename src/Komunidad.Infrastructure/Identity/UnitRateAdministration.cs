using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<UnitRateInputsItem> ReadRateInputsAsync(Guid unitId, long after, int limit, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireManagementAsync(ct);
        var unit = await FindUnitAsync(unitId, ct);
        var rows = await database.BillableSpaces.AsNoTracking().Where(x => x.UnitId == unitId && x.Sequence > after)
            .OrderBy(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        return new UnitRateInputsItem(unit.AreaSqm, unit.DuesClass, unit.ShareWeight,
            new AdministrationPage<BillableSpaceItem>(rows.Take(limit).Select(ToItem).ToList(),
                rows.Count > limit ? rows[limit - 1].Sequence : null));
    }

    public async Task SetRateInputsAsync(Guid unitId, SetUnitRateInputsRequest request, CancellationToken ct)
    {
        var duesClass = NormalizeRateClass(request.DuesClass);
        if (request.ShareWeight is { } share && (share <= 0 || share >= 10_000_000_000m || decimal.Round(share, 4) != share))
        {
            throw new AdministrationException("unit.invalid_share_weight");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        var unit = await FindUnitAsync(unitId, ct);
        unit.SetRateInputs(duesClass, request.ShareWeight);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<BillableSpaceItem> CreateBillableSpaceAsync(Guid unitId, CreateBillableSpaceRequest request, CancellationToken ct)
    {
        var code = NormalizeCode(request.Code);
        var kind = ReadSpaceKind(request.Kind, request.AreaSqm);
        var rateClass = NormalizeRateClass(request.RateClass);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        await RequireUnitAsync(unitId, ct);
        if (await database.BillableSpaces.AnyAsync(x => x.UnitId == unitId && x.Code == code, ct))
        {
            throw new AdministrationException("unit.duplicate_space_code", AdministrationError.Conflict);
        }
        var space = new BillableSpace(database.CurrentTenantId!.Value, unitId, code, kind, request.AreaSqm, rateClass);
        database.BillableSpaces.Add(space);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToItem(space);
    }

    public async Task<BillableSpaceItem> UpdateBillableSpaceAsync(Guid unitId, Guid spaceId, UpdateBillableSpaceRequest request, CancellationToken ct)
    {
        var kind = ReadSpaceKind(request.Kind, request.AreaSqm);
        var rateClass = NormalizeRateClass(request.RateClass);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        var space = await database.BillableSpaces.SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == spaceId, ct)
            ?? throw new AdministrationException("unit.space_not_found", AdministrationError.NotFound);
        space.Update(kind, request.AreaSqm, rateClass, request.Active);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToItem(space);
    }

    internal static string? NormalizeRateClass(string? value) => string.IsNullOrWhiteSpace(value) ? null :
        NormalizeUnitCode(value) ?? throw new AdministrationException("unit.invalid_rate_class");

    private static BillableSpaceKind ReadSpaceKind(string kind, decimal? areaSqm)
    {
        if (areaSqm is { } area && !IsValidUnitArea(area)) { throw new AdministrationException("unit.invalid_area"); }
        return ParsePropertyEnum<BillableSpaceKind>(kind);
    }

    private static BillableSpaceItem ToItem(BillableSpace space) =>
        new(space.Id, space.Sequence, space.Code, space.Kind.ToString(), space.AreaSqm, space.RateClass, space.Active);
}
