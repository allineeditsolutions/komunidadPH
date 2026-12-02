using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class DeveloperProjectAdministration
{
    public async Task<DeveloperInventory> ReadInventoryAsync(long after, string? search, CancellationToken ct)
    {
        const int pageSize = 50;
        search = search?.Trim();
        if (after < 0 || search is { Length: > 80 } || search?.Any(char.IsControl) == true) { throw InvalidInventory(); }
        var now = clock.GetUtcNow();
        var today = InventoryDate(now);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var (project, roles) = await RequireInventoryAsync(RolePermissions.DeveloperInventoryRead, now, ct);
        var name = await database.Associations.Select(row => row.Name).SingleAsync(ct);
        var inventory = database.DeveloperInventoryUnits.AsNoTracking();
        var unsoldRows = DeveloperDuesLedger.Unsold(database, today);
        var unsold = await unsoldRows.CountAsync(ct);
        var sold = await inventory.CountAsync(row => row.SoldOn <= today, ct);
        var unclassified = await database.Units.CountAsync(ct) - unsold - sold;
        var charges = DeveloperDuesLedger.Charges(database, now, today);
        var latest = await charges.MaxAsync(row => (DateOnly?)row.DueOn, ct);
        var monthlyCharges = charges.Where(row => row.DueOn == latest &&
            unsoldRows.Any(unit => unit.UnitId == row.UnitId));
        var monthly = await monthlyCharges.SumAsync(row => (decimal)row.AmountCentavos, ct);
        var outstanding = await charges.SumAsync(row => row.OutstandingCentavos, ct);
        var available = database.Units.AsNoTracking().Where(unit => unit.Sequence > after);
        if (!string.IsNullOrEmpty(search)) { available = available.Where(unit => unit.Code.ToLower().Contains(search.ToLower())); }
        var page = await (from unit in available
                          join designation in inventory on unit.Id equals designation.UnitId into designations
                          from designation in designations.DefaultIfEmpty()
                          orderby unit.Sequence
                          select new { unit.Id, unit.Code, unit.Sequence, StartsOn = (DateOnly?)designation.StartsOn, designation.SoldOn })
            .Take(pageSize + 1).ToListAsync(ct);
        var ids = page.Take(pageSize).Select(row => row.Id).ToArray();
        var balances = await charges.Where(row => ids.Contains(row.UnitId)).GroupBy(row => row.UnitId)
            .Select(group => new { UnitId = group.Key, Due = group.Sum(row => row.OutstandingCentavos) })
            .ToDictionaryAsync(row => row.UnitId, row => DeveloperDuesLedger.Amount(row.Due), ct);
        var assessments = await monthlyCharges.Where(row => ids.Contains(row.UnitId)).GroupBy(row => row.UnitId)
            .Select(group => new { UnitId = group.Key, Amount = group.Sum(row => (decimal)row.AmountCentavos) })
            .ToDictionaryAsync(row => row.UnitId, row => (long?)DeveloperDuesLedger.Amount(row.Amount), ct);
        return new DeveloperInventory(name, today, unsold, sold, unclassified, DeveloperDuesLedger.Amount(monthly),
            DeveloperDuesLedger.Amount(outstanding), latest is not null,
            project.Stage != ProjectStage.TurnedOver && roles.Contains(AssociationRole.DeveloperRepresentative),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsPost)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsReverse)),
            page.Take(pageSize).Select(row => new DeveloperInventoryRow(row.Id, row.Code, row.StartsOn,
                row.SoldOn, assessments.GetValueOrDefault(row.Id), balances.GetValueOrDefault(row.Id))).ToList(),
            page.Count > pageSize ? page[pageSize - 1].Sequence : null);
    }

    public async Task SaveInventoryAsync(Guid unitId, DeveloperInventoryChange request, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (project, _) = await RequireInventoryAsync(RolePermissions.DeveloperInventoryEdit, now, ct);
        if (project.Stage == ProjectStage.TurnedOver) { throw InventoryConflict(); }
        if (!await database.Units.AnyAsync(unit => unit.Id == unitId, ct)) { throw Missing(); }
        var inventory = await database.DeveloperInventoryUnits.SingleOrDefaultAsync(row => row.UnitId == unitId, ct);
        var startsOn = request.StartsOn ?? inventory?.StartsOn ?? throw InvalidInventory();
        if (startsOn.Year < 1900 || startsOn > InventoryDate(now) ||
            request.SoldOn is { } soldOn && (soldOn < startsOn || soldOn.Year > 9998)) { throw InvalidInventory(); }

        var postedDates = from charge in database.DuesChargeEntries
                          join run in database.BillingRuns on charge.BillingRunId equals run.Id
                          where charge.UnitId == unitId
                          select new { charge.DeveloperLiable, run.DueOn };
        if (inventory is null)
        {
            if (await postedDates.AnyAsync(row => row.DueOn >= startsOn &&
                (request.SoldOn == null || row.DueOn < request.SoldOn), ct)) { throw InventoryConflict(); }
            database.DeveloperInventoryUnits.Add(new DeveloperInventoryUnit(project.TenantId, unitId, startsOn, request.SoldOn));
        }
        else
        {
            if (inventory.StartsOn == startsOn && inventory.SoldOn == request.SoldOn) { return; }
            if (inventory.StartsOn != startsOn || inventory.SoldOn is not null || request.SoldOn is not { } sale ||
                await postedDates.AnyAsync(row => row.DeveloperLiable && row.DueOn >= sale, ct)) { throw InventoryConflict(); }
            inventory.RecordSale(sale);
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<DeveloperPaymentReceipt>> ReadDeveloperPaymentsAsync(Guid unitId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var (_, roles) = await RequireInventoryAsync(RolePermissions.DeveloperInventoryRead, clock.GetUtcNow(), ct);
        var canPost = roles.Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsPost));
        return await database.OfficePayments.AsNoTracking().Where(payment => payment.UnitId == unitId &&
                database.DeveloperDuesAllocations.Any(allocation => allocation.PaymentId == payment.Id))
            .OrderByDescending(payment => payment.PostedAt).ThenBy(payment => payment.Id).Take(50)
            .Select(payment => new DeveloperPaymentReceipt(payment.Id, payment.AmountCentavos, payment.Method,
                canPost ? payment.InvoiceNumber : null, payment.ReceivedOn,
                database.OfficePaymentReversals.Any(reversal => reversal.PaymentId == payment.Id))).ToListAsync(ct);
    }

    private async Task<(DeveloperProject Project, List<AssociationRole> Roles)> RequireInventoryAsync(
        string permission, DateTimeOffset now, CancellationToken ct)
    {
        var user = RequireActor();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, permission))) { throw Denied(); }
        var project = await database.DeveloperProjects.AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Missing();
        return (project, roles);
    }

    private static DateOnly InventoryDate(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
    private static AdministrationException InvalidInventory() => new("inventory.invalid");
    private static AdministrationException InventoryConflict() => new("inventory.conflict", AdministrationError.Conflict);
}
