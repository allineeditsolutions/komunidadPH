using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<BudgetReport> ReadBudgetAsync(int? year, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var (user, roles) = await RequireBudgetRoleAsync(RolePermissions.BudgetsRead, now, ct);
        var today = PlanToday(now);
        var selectedYear = year ?? today.Year;
        ValidateBudgetYear(selectedYear);
        var start = new DateOnly(selectedYear, 1, 1);
        var end = new DateOnly(selectedYear, 12, 31);
        var rows = await ApprovedExpenseEntries(start, end < today ? end : today, now)
            .GroupBy(x => new { x.Fund, x.Category })
            .Select(group => new { group.Key.Fund, group.Key.Category, Total = group.Sum(x => (decimal)x.AmountCentavos) }).ToListAsync(ct);
        if (rows.Sum(x => x.Total) > BillingRun.MaxTotalCentavos) { throw new AdministrationException("budget.total_out_of_range"); }
        var revisions = BudgetRevisions(selectedYear, now)
            .Select(x => new { x.Id, x.Sequence, x.Lines, x.Approved, x.ProposedBy, x.DecidedAt, x.DeclineReason });
        var approved = await revisions.FirstOrDefaultAsync(x => x.Approved == true && x.DecidedAt <= now, ct);
        var pending = await revisions.FirstOrDefaultAsync(x => x.Approved == null || x.DecidedAt > now, ct);
        var newestSequence = Math.Max(approved?.Sequence ?? 0, pending?.Sequence ?? 0);
        var declined = await revisions.FirstOrDefaultAsync(x => x.Approved == false && x.DecidedAt <= now && x.Sequence > newestSequence, ct);
        return new BudgetReport(selectedYear, today,
            approved is null ? null : new BudgetRevision(approved.Id, ReadBudgetLines(approved.Lines), approved.DecidedAt, false, null),
            pending is null ? null : new BudgetRevision(pending.Id, ReadBudgetLines(pending.Lines), null,
                pending.ProposedBy != user && roles.Contains(AssociationRole.BoardMember), null),
            declined is null ? null : new BudgetRevision(declined.Id, ReadBudgetLines(declined.Lines), declined.DecidedAt, false, declined.DeclineReason),
            rows.Select(x => new BudgetLine(x.Fund, x.Category, (long)x.Total)).ToList(), AssociationExpense.Categories, AssociationExpense.Funds);
    }

    public async Task ProposeBudgetAsync(ProposeBudgetRequest request, CancellationToken ct)
    {
        ValidateBudgetYear(request.Year);
        if (request.Id == Guid.Empty || request.Lines is not { Count: > 0 and <= 14 } ||
            request.Lines.Any(x => x is null || !AssociationExpense.Funds.Contains(x.Fund) ||
                !AssociationExpense.Categories.Contains(x.Category) || x.AmountCentavos is < 0 or > AssociationExpense.MaxCentavos) ||
            request.Lines.Select(x => (x.Fund, x.Category)).Distinct().Count() != request.Lines.Count)
        {
            throw new AdministrationException("budget.invalid_lines");
        }
        var lines = request.Lines.OrderBy(x => x.Fund, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToArray();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (user, _) = await RequireBudgetRoleAsync(RolePermissions.BudgetsPropose, now, ct);
        var existing = await database.AnnualBudgets.AsNoTracking().Where(x => x.Id == request.Id)
            .Select(x => new { x.ProposedBy, x.Year, x.Lines }).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (existing.ProposedBy == user && existing.Year == request.Year && ReadBudgetLines(existing.Lines).SequenceEqual(lines)) { return; }
            throw new AdministrationException("budget.request_conflict", AdministrationError.Conflict);
        }
        if (await database.AnnualBudgets.AnyAsync(x => x.Year == request.Year && x.Approved == null, ct))
        {
            throw new AdministrationException("budget.pending_exists", AdministrationError.Conflict);
        }
        var payload = JsonSerializer.Serialize(lines, JsonSerializerOptions.Web);
        database.AnnualBudgets.Add(new AnnualBudget(database.CurrentTenantId!.Value, request.Id, request.Year, payload, user, now));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task DecideBudgetAsync(Guid id, byte[]? resolution, string? declineReason, CancellationToken ct)
    {
        declineReason = declineReason?.Trim();
        if (resolution is null)
        {
            if (declineReason is not { Length: > 0 and <= 240 } || declineReason.Any(char.IsControl))
            {
                throw new AdministrationException("budget.invalid_reason");
            }
        }
        else if (resolution.Length is <= 5 or > SettingResolution.MaxBytes || !resolution.AsSpan().StartsWith("%PDF-"u8))
        {
            throw new AdministrationException("settings.resolution_invalid");
        }
        var digest = resolution is null ? null : Convert.ToHexStringLower(SHA256.HashData(resolution));
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (user, _) = await RequireBudgetRoleAsync(RolePermissions.BudgetsDecide, now, ct);
        var budget = await database.AnnualBudgets.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AdministrationException("budget.not_found", AdministrationError.NotFound);
        if (budget.ProposedBy == user) { throw Denied(); }
        if (budget.Approved is not null)
        {
            if (budget.DecidedBy == user && budget.ResolutionSha256 == digest && budget.DeclineReason == declineReason) { return; }
            throw new AdministrationException("budget.already_decided", AdministrationError.Conflict);
        }
        budget.Decide(user, now, resolution, digest, declineReason);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<byte[]> ReadBudgetResolutionAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await RequireBudgetRoleAsync(RolePermissions.BudgetsRead, clock.GetUtcNow(), ct);
        return await database.AnnualBudgets.AsNoTracking().Where(x => x.Id == id && x.Approved == true)
            .Select(x => x.Resolution).SingleOrDefaultAsync(ct)
            ?? throw new AdministrationException("settings.resolution_not_found", AdministrationError.NotFound);
    }

    private async Task<(Guid User, List<AssociationRole> Roles)> RequireBudgetRoleAsync(string permission, DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user) { throw Denied(); }
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, permission))) { throw Denied(); }
        return (user, roles);
    }

    private static void ValidateBudgetYear(int year)
    {
        if (year is < 2000 or > 2100) { throw new AdministrationException("budget.invalid_year"); }
    }

    private static BudgetLine[] ReadBudgetLines(string payload) => JsonSerializer.Deserialize<BudgetLine[]>(payload, JsonSerializerOptions.Web)!;

    private IOrderedQueryable<AnnualBudget> BudgetRevisions(int year, DateTimeOffset now) =>
        database.AnnualBudgets.AsNoTracking().Where(x => x.Year == year && x.ProposedAt <= now)
            .OrderByDescending(x => x.Sequence);
}
