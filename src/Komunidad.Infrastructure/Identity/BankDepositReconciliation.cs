using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<BankDepositItem> ReconcileBankDepositAsync(Guid id, ReconcileBankDepositRequest request, CancellationToken ct)
    {
        var reference = request.StatementReference?.Trim().ToUpperInvariant();
        if (reference is not { Length: > 0 and <= 80 } || reference.Any(char.IsControl) || request.StatementOn == DateOnly.MinValue)
        {
            throw new AdministrationException("deposit.invalid_statement");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var (user, now, verified) = await RequireVerifiedDepositAsync(id, ct);
        if (request.StatementOn > DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime))
        {
            throw new AdministrationException("deposit.invalid_statement");
        }
        var amount = await database.BankDeposits.Where(x => x.Id == id).Select(x => x.AmountCentavos).SingleAsync(ct);
        if (amount != request.AmountCentavos) { throw new AdministrationException("deposit.statement_amount_mismatch"); }
        if (await database.BankDepositCorrections.AnyAsync(x => x.DepositId == id, ct))
        {
            throw new AdministrationException("deposit.corrected", AdministrationError.Conflict);
        }
        var existing = await database.BankDepositMatches.AsNoTracking().SingleOrDefaultAsync(x => x.DepositId == id, ct);
        if (existing is not null)
        {
            if (existing.StatementOn != request.StatementOn || existing.StatementReference != reference)
            {
                throw new AdministrationException("deposit.already_reconciled", AdministrationError.Conflict);
            }
            return ToDepositItem(await DepositItems().SingleAsync(x => x.Id == id, ct), true);
        }
        if (await database.BankDepositMatches.AnyAsync(x => x.Bank == verified.Bank && x.StatementOn == request.StatementOn &&
            x.StatementReference == reference && !database.BankDepositCorrections.Any(c => c.DepositId == x.DepositId), ct))
        {
            throw new AdministrationException("deposit.statement_already_matched", AdministrationError.Conflict);
        }
        database.BankDepositMatches.Add(new BankDepositMatch(verified, request.StatementOn, reference, amount, user, now));
        var result = await SaveDepositAdjustmentAsync(id, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<BankDepositItem> CorrectBankDepositAsync(Guid id, CorrectBankDepositRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (reason is not { Length: > 0 and <= 240 } || reason.Any(char.IsControl))
        {
            throw new AdministrationException("deposit.invalid_correction_reason");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var (user, now, verified) = await RequireVerifiedDepositAsync(id, ct);
        var existing = await database.BankDepositCorrections.AsNoTracking().SingleOrDefaultAsync(x => x.DepositId == id, ct);
        if (existing is not null)
        {
            if (existing.Reason != reason) { throw new AdministrationException("deposit.corrected", AdministrationError.Conflict); }
            return ToDepositItem(await DepositItems().SingleAsync(x => x.Id == id, ct), true);
        }
        if (await database.BankDepositMatches.AnyAsync(x => x.DepositId == id && x.MatchedAt > now, ct))
        {
            throw new AdministrationException("deposit.invalid_adjustment_date", AdministrationError.Conflict);
        }
        database.BankDepositCorrections.Add(new BankDepositCorrection(verified, reason, user, now));
        var result = await SaveDepositAdjustmentAsync(id, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<BankDepositItem> SaveDepositAdjustmentAsync(Guid id, CancellationToken ct)
    {
        await database.SaveChangesAsync(ct);
        return ToDepositItem(await DepositItems().SingleAsync(x => x.Id == id, ct), true);
    }

    private async Task<(Guid User, DateTimeOffset Now, BankDepositDecision Verified)> RequireVerifiedDepositAsync(Guid id, CancellationToken ct)
    {
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        if (!actor.CompletedMfa || actor.UserId is not { } user || !await CanAdjustBankDepositAsync(user, now, ct)) { throw Denied(); }
        var verified = await database.BankDepositDecisions.AsNoTracking().SingleOrDefaultAsync(x => x.DepositId == id && x.Approved, ct)
            ?? throw new AdministrationException("deposit.verified_required", AdministrationError.Conflict);
        if (verified.DecidedAt > now) { throw new AdministrationException("deposit.invalid_adjustment_date", AdministrationError.Conflict); }
        return (user, now, verified);
    }

    private async Task<bool> CanAdjustBankDepositAsync(Guid user, DateTimeOffset now, CancellationToken ct)
        => (await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
            .Any(role => RolePermissions.Grants(role, RolePermissions.BankDepositsReconcile));
}
