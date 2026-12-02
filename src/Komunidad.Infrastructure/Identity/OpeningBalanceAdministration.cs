using System.Data;
using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class OpeningBalanceAdministration(KomunidadDbContext database, AdministrationActor actor, TimeProvider clock)
{
    public async Task<OpeningBalanceImportResult> ImportAsync(byte[] workbook, DateOnly asOf, CancellationToken ct)
    {
        if (asOf == DateOnly.MinValue || asOf > DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8)).DateTime))
        {
            throw new AdministrationException("import.invalid_as_of");
        }
        var (rows, issues) = OpeningBalanceWorkbook.Read(workbook);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var user = await RequireAsync(RolePermissions.OpeningBalancesRead, ct);
        var codes = rows.Select(x => x.Code).Distinct().ToArray();
        var units = await database.Units.AsNoTracking().Where(x => codes.Contains(x.Code))
            .ToDictionaryAsync(x => x.Code, x => x.Id, ct);
        var ids = units.Values.ToArray();
        var occupied = (await database.OpeningBalances.AsNoTracking().Where(x => ids.Contains(x.UnitId) && x.FlagReason == null)
            .Select(x => x.UnitId).ToListAsync(ct)).ToHashSet();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!seen.Add(row.Code)) { issues.Add(new(row.Number, "import.duplicate_unit")); }
            else if (!units.TryGetValue(row.Code, out var unit)) { issues.Add(new(row.Number, "import.unknown_unit")); }
            else if (occupied.Contains(unit)) { issues.Add(new(row.Number, "import.unit_already_staged")); }
        }
        if (issues.Count > 0) { return new OpeningBalanceImportResult(null, 0, 0, issues.OrderBy(x => x.Row).ToArray()); }

        var importId = Guid.NewGuid();
        var hash = Convert.ToHexStringLower(SHA256.HashData(workbook));
        var now = clock.GetUtcNow();
        database.OpeningBalances.AddRange(rows.Select(row => new OpeningBalance(database.CurrentTenantId!.Value,
            units[row.Code], importId, row.Number, hash, row.Centavos, asOf, user, now)));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new OpeningBalanceImportResult(importId, rows.Count, rows.Sum(x => x.Centavos), []);
    }

    public async Task<AdministrationPage<OpeningBalanceItem>> ListAsync(long after, int limit, bool pendingOnly, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireAsync(RolePermissions.OpeningBalancesRead, ct);
        var rows = await (from opening in database.OpeningBalances.AsNoTracking()
                          join unit in database.Units.AsNoTracking()
                              on new { opening.TenantId, opening.UnitId } equals new { unit.TenantId, UnitId = unit.Id }
                          where opening.Sequence > after && (!pendingOnly || opening.DecidedAt == null)
                          orderby opening.Sequence
                          select new { Opening = opening, unit.Code }).Take(limit + 1).ToListAsync(ct);
        return new AdministrationPage<OpeningBalanceItem>(rows.Take(limit).Select(x => ToItem(x.Opening, x.Code)).ToList(),
            rows.Count > limit ? rows[limit - 1].Opening.Sequence : null);
    }

    public async Task<OpeningBalanceItem> DecideAsync(Guid id, OpeningBalanceDecision request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (request.Approved ? !string.IsNullOrEmpty(reason) : reason is not { Length: > 0 and <= 240 } || reason.Any(char.IsControl))
        {
            throw new AdministrationException("import.invalid_flag_reason");
        }
        reason = request.Approved ? null : reason;
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var officer = await RequireAsync(RolePermissions.OpeningBalancesSignOff, ct);
        var opening = await database.OpeningBalances.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AdministrationException("import.opening_not_found", AdministrationError.NotFound);
        var code = await database.Units.Where(x => x.Id == opening.UnitId).Select(x => x.Code).SingleAsync(ct);
        if (opening.DecidedAt.HasValue)
        {
            if (opening.FlagReason == reason) { return ToItem(opening, code); }
            throw new AdministrationException("import.opening_already_reviewed", AdministrationError.Conflict);
        }
        opening.Decide(officer, clock.GetUtcNow(), reason);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToItem(opening, code);
    }

    private async Task<Guid> RequireAsync(string permission, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, clock.GetUtcNow(), ct)).Any(x => RolePermissions.Grants(x, permission)))
        {
            throw new AdministrationException("import.access_denied", AdministrationError.Forbidden);
        }
        return user;
    }

    private static OpeningBalanceItem ToItem(OpeningBalance row, string code)
        => new(row.Id, row.Sequence, row.UnitId, code, row.ImportId, row.SourceRow, row.AmountCentavos, row.AsOf,
            !row.DecidedAt.HasValue ? "pending" : row.FlagReason is null ? "posted" : "flagged", row.DecidedBy, row.DecidedAt, row.FlagReason);
}
