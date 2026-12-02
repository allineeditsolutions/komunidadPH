using System.Data;
using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<ExpensesPage> ListExpensesAsync(long? before, int limit, bool boardQueue, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(before ?? 0, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var (user, roles) = await RequireExpenseAccessAsync(now, ct);
        if (boardQueue && !roles.Contains(AssociationRole.BoardMember)) { throw Denied(); }
        var rows = await database.AssociationExpenses.AsNoTracking()
            .Where(x => (before == null || x.Sequence < before) &&
                (!boardQueue || x.Approved == null && x.AmountCentavos > x.ApprovalLimitCentavos))
            .OrderByDescending(x => x.Sequence).Take(limit + 1)
            .Select(x => new { x.Sequence, Item = new ExpenseItem(x.Id, x.ExpenseOn, x.Category, x.Fund, x.Payee, x.AmountCentavos,
                x.ApprovalLimitCentavos, x.Approved == true ? "Approved" : x.Approved == false ? "Rejected" :
                    x.AmountCentavos > x.ApprovalLimitCentavos ? "Needs board approval" : "Pending",
                x.Approved == null && (x.AmountCentavos > x.ApprovalLimitCentavos
                    ? roles.Contains(AssociationRole.BoardMember) && x.SubmittedBy != user : roles.Contains(AssociationRole.Treasurer)),
                x.DecisionReason) }).ToListAsync(ct);
        return new ExpensesPage(PlanToday(now), await ReadExpenseLimitAsync(now, ct),
            new AdministrationPage<ExpenseItem>(rows.Take(limit).Select(x => x.Item).ToList(), rows.Count > limit ? rows[limit - 1].Sequence : null));
    }

    public async Task SubmitExpenseAsync(SubmitExpenseRequest request, CancellationToken ct)
    {
        var payee = request.Payee?.Trim();
        if (request.Id == Guid.Empty || request.AmountCentavos is <= 0 or > AssociationExpense.MaxCentavos ||
            request.ExpenseOn == DateOnly.MinValue || payee is not { Length: > 0 and <= 120 } || payee.Any(char.IsControl) ||
            !AssociationExpense.Funds.Contains(request.Fund) || !AssociationExpense.Categories.Contains(request.Category))
        {
            throw new AdministrationException("expense.invalid_details");
        }
        var evidenceType = ExpenseEvidenceType(request.Evidence);
        var digest = Convert.ToHexStringLower(SHA256.HashData(request.Evidence));
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (user, roles) = await RequireExpenseAccessAsync(now, ct);
        if (!roles.Contains(AssociationRole.Treasurer)) { throw Denied(); }
        if (request.ExpenseOn > PlanToday(now)) { throw new AdministrationException("expense.invalid_details"); }
        var existing = await database.AssociationExpenses.AsNoTracking().Where(x => x.Id == request.Id)
            .Select(x => new { x.SubmittedBy, x.ExpenseOn, x.Category, x.Fund, x.Payee, x.AmountCentavos, x.EvidenceSha256 }).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (existing.SubmittedBy == user && existing.ExpenseOn == request.ExpenseOn && existing.Category == request.Category &&
                existing.Fund == request.Fund && existing.Payee == payee && existing.AmountCentavos == request.AmountCentavos &&
                existing.EvidenceSha256 == digest) { return; }
            throw new AdministrationException("expense.request_conflict", AdministrationError.Conflict);
        }
        database.AssociationExpenses.Add(new AssociationExpense(database.CurrentTenantId!.Value, request.Id, request.ExpenseOn,
            request.Category, request.Fund, payee, request.AmountCentavos, await ReadExpenseLimitAsync(now, ct), user, now,
            request.Evidence, evidenceType, digest));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task DecideExpenseAsync(Guid id, DecideExpenseRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (request.Approved is not { } approved ||
            (approved ? !string.IsNullOrEmpty(reason) : reason is not { Length: > 0 and <= 240 } || reason.Any(char.IsControl)))
        {
            throw new AdministrationException("expense.invalid_decision");
        }
        reason = approved ? null : reason;
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (user, roles) = await RequireExpenseAccessAsync(now, ct);
        var expense = await database.AssociationExpenses.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw MissingExpense();
        if (expense.AmountCentavos > expense.ApprovalLimitCentavos
            ? !roles.Contains(AssociationRole.BoardMember) || expense.SubmittedBy == user : !roles.Contains(AssociationRole.Treasurer))
        {
            throw Denied();
        }
        if (expense.Approved is not null)
        {
            if (expense.Approved == approved && expense.DecidedBy == user && expense.DecisionReason == reason) { return; }
            throw new AdministrationException("expense.already_decided", AdministrationError.Conflict);
        }
        expense.Decide(approved, reason, user, now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<ExpenseEvidence> ReadExpenseEvidenceAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await RequireExpenseAccessAsync(clock.GetUtcNow(), ct);
        return await database.AssociationExpenses.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new ExpenseEvidence(x.Evidence, x.EvidenceType)).SingleOrDefaultAsync(ct) ?? throw MissingExpense();
    }

    private async Task<(Guid User, List<AssociationRole> Roles)> RequireExpenseAccessAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user) { throw Denied(); }
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, RolePermissions.ExpensesRead))) { throw Denied(); }
        return (user, roles);
    }

    private async Task<long> ReadExpenseLimitAsync(DateTimeOffset now, CancellationToken ct)
    {
        var type = await database.Associations.Select(x => x.Type).SingleAsync(ct);
        return 100L * (await settings.ResolveAsync(type, now, ct)).Single(x => x.Key == SettingCatalog.ExpenseApprovalLimit).Value.GetInt32();
    }

    private static string ExpenseEvidenceType(byte[]? evidence)
    {
        if (evidence is { Length: > 0 and <= AssociationExpense.MaxEvidenceBytes })
        {
            var header = evidence.AsSpan();
            if (header.Length >= 24 && header.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) { return "image/png"; }
            if (header.Length >= 4 && header.StartsWith(new byte[] { 255, 216, 255 }) && header.EndsWith(new byte[] { 255, 217 })) { return "image/jpeg"; }
            if (header.Length >= 12 && header.StartsWith("%PDF-"u8) && header.IndexOf("%%EOF"u8) >= 0) { return "application/pdf"; }
        }
        throw new AdministrationException("expense.invalid_evidence");
    }

    private static AdministrationException MissingExpense() => new("expense.not_found", AdministrationError.NotFound);
}
