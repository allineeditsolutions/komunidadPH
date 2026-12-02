using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<BankDepositItem> SubmitBankDepositAsync(Guid unitId, SubmitBankDepositRequest request, CancellationToken ct)
    {
        var bank = request.Bank?.Trim().ToUpperInvariant();
        var reference = request.Reference?.Trim().ToUpperInvariant();
        if (request.RequestId == Guid.Empty || request.AmountCentavos is <= 0 or > OfficePayment.MaxCentavos ||
            bank is not { Length: > 0 and <= 60 } || reference is not { Length: > 0 and <= 80 } ||
            bank.Any(char.IsControl) || reference.Any(char.IsControl))
        {
            throw new AdministrationException("deposit.invalid_details");
        }
        var proofType = ReadDepositProofType(request.Proof);
        var digest = Convert.ToHexStringLower(SHA256.HashData(request.Proof));
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = actor.UserId ?? throw Denied();
        if (!await CanSubmitDepositAsync(unitId, user, now, ct)) { throw Denied(); }
        var unit = await database.Units.AsNoTracking().SingleAsync(x => x.Id == unitId, ct);
        var existing = await database.BankDeposits.AsNoTracking().Where(x => x.Id == request.RequestId)
            .Select(x => new { x.UnitId, x.SubmittedBy, x.AmountCentavos, x.Bank, x.Reference, x.ProofSha256 }).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (existing.UnitId == unitId && existing.SubmittedBy == user && existing.AmountCentavos == request.AmountCentavos &&
                existing.Bank == bank && existing.Reference == reference && existing.ProofSha256 == digest)
            {
                return ToDepositItem(await DepositItems().SingleAsync(x => x.Id == request.RequestId, ct));
            }
            throw new AdministrationException("deposit.request_conflict", AdministrationError.Conflict);
        }
        var deposit = new BankDeposit(request.RequestId, unit.TenantId, unitId, user, now, request.AmountCentavos,
            bank, reference, proofType, request.Proof, digest);
        database.BankDeposits.Add(deposit);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new BankDepositItem(deposit.Id, unit.Code, deposit.AmountCentavos, bank, reference, deposit.SubmittedAt, "Pending", null, null);
    }

    public async Task<AdministrationPage<BankDepositItem>> ListBankDepositsAsync(Guid? unitId, long? before, int limit, bool pendingOnly, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(before ?? 0, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var rows = DepositItems().Where(x => before == null || x.Sequence < before);
        var canAdjust = false;
        if (unitId is { } unit)
        {
            var user = actor.UserId ?? throw Denied();
            if (!await CanSubmitDepositAsync(unit, user, clock.GetUtcNow(), ct)) { throw Denied(); }
            rows = rows.Where(x => x.UnitId == unit && x.SubmittedBy == user);
        }
        else if (actor.CompletedMfa && actor.UserId is { } reviewer)
        {
            canAdjust = await CanAdjustBankDepositAsync(reviewer, clock.GetUtcNow(), ct);
        }
        if (pendingOnly) { rows = rows.Where(x => x.Approved == null); }
        var page = await rows.OrderByDescending(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        return new AdministrationPage<BankDepositItem>(page.Take(limit).Select(row => ToDepositItem(row, canAdjust)).ToList(),
            page.Count > limit ? page[limit - 1].Sequence : null);
    }

    public async Task<BankDepositProof> ReadBankDepositProofAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        return await database.BankDeposits.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new BankDepositProof(x.Proof, x.ProofType)).SingleOrDefaultAsync(ct) ?? throw MissingDeposit();
    }

    public async Task<BankDepositItem> ReviewBankDepositAsync(Guid id, ReviewBankDepositRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (request.Approved ? !string.IsNullOrEmpty(reason) : reason is not { Length: > 0 and <= 240 } || reason.Any(char.IsControl))
        {
            throw new AdministrationException("deposit.invalid_reason");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.BankDepositsReview))) { throw Denied(); }
        var deposit = await database.BankDeposits.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw MissingDeposit();
        var existing = await database.BankDepositDecisions.AsNoTracking().SingleOrDefaultAsync(x => x.DepositId == id, ct);
        if (existing is not null)
        {
            if (existing.Approved != request.Approved || existing.RejectionReason != (request.Approved ? null : reason))
            {
                throw new AdministrationException("deposit.already_reviewed", AdministrationError.Conflict);
            }
        }
        else
        {
            if (request.Approved && await database.BankDepositDecisions.AnyAsync(x => x.Approved &&
                x.Bank == deposit.Bank && x.Reference == deposit.Reference &&
                !database.BankDepositCorrections.Any(correction => correction.DepositId == x.DepositId), ct))
            {
                throw new AdministrationException("deposit.duplicate_reference", AdministrationError.Conflict);
            }
            database.BankDepositDecisions.Add(new BankDepositDecision(deposit, request.Approved, request.Approved ? null : reason, user, now));
            await database.SaveChangesAsync(ct);
            var item = ToDepositItem(await DepositItems().SingleAsync(x => x.Id == id, ct));
            await transaction.CommitAsync(ct);
            return item;
        }
        return ToDepositItem(await DepositItems().SingleAsync(x => x.Id == id, ct));
    }

    private IQueryable<DepositRow> DepositItems() =>
        from deposit in database.BankDeposits.AsNoTracking()
        join unit in database.Units.AsNoTracking() on new { deposit.TenantId, Id = deposit.UnitId } equals new { unit.TenantId, unit.Id }
        join decision in database.BankDepositDecisions.AsNoTracking()
            on new { deposit.TenantId, deposit.Id } equals new { decision.TenantId, Id = decision.DepositId } into reviews
        from review in reviews.DefaultIfEmpty()
        join match in database.BankDepositMatches.AsNoTracking()
            on new { deposit.TenantId, deposit.Id } equals new { match.TenantId, Id = match.DepositId } into matches
        from match in matches.DefaultIfEmpty()
        join correction in database.BankDepositCorrections.AsNoTracking()
            on new { deposit.TenantId, deposit.Id } equals new { correction.TenantId, Id = correction.DepositId } into corrections
        from correction in corrections.DefaultIfEmpty()
        select new DepositRow
        {
            Sequence = deposit.Sequence, UnitId = deposit.UnitId, SubmittedBy = deposit.SubmittedBy, Id = deposit.Id,
            UnitCode = unit.Code, AmountCentavos = deposit.AmountCentavos, Bank = deposit.Bank, Reference = deposit.Reference,
            SubmittedAt = deposit.SubmittedAt, Approved = (bool?)review.Approved, RejectionReason = review.RejectionReason,
            DecidedAt = (DateTimeOffset?)review.DecidedAt, StatementOn = (DateOnly?)match.StatementOn,
            StatementReference = match.StatementReference, CorrectedAt = (DateTimeOffset?)correction.CorrectedAt
        };

    private static BankDepositItem ToDepositItem(DepositRow row, bool canAdjust = false)
    {
        var status = row.Approved switch
        {
            true when row.CorrectedAt != null => "Corrected",
            true when row.StatementOn != null => "Reconciled",
            true => "Verified",
            false => "Rejected",
            null => "Pending"
        };
        return new BankDepositItem(row.Id, row.UnitCode, row.AmountCentavos, row.Bank, row.Reference, row.SubmittedAt,
            status, row.RejectionReason, row.DecidedAt, canAdjust && status == "Verified",
            canAdjust && (status is "Verified" or "Reconciled"),
            canAdjust && row.StatementOn is { } date ? new BankStatementMatch(date, row.StatementReference!) : null);
    }

    private async Task<bool> CanSubmitDepositAsync(Guid unitId, Guid user, DateTimeOffset now, CancellationToken ct)
    {
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) { return false; }
        var grantingRoles = await settings.GrantingRolesAsync(roles, RolePermissions.UnitRead, now, ct);
        return (grantingRoles.Contains(AssociationRole.Owner) &&
                    await UnitBillingAccess.OwnerGrants(database, user, now).AnyAsync(grant => grant.UnitId == unitId, ct)) ||
            (grantingRoles.Contains(AssociationRole.Resident) &&
                await UnitBillingAccess.BillToTerms(database, user, now).AnyAsync(term => term.UnitId == unitId, ct));
    }

    private static string ReadDepositProofType(byte[]? proof)
    {
        if (proof is not { Length: > 0 and <= BankDeposit.MaxProofBytes })
        {
            throw new AdministrationException("deposit.invalid_proof");
        }
        ReadOnlySpan<byte> png = [137, 80, 78, 71, 13, 10, 26, 10];
        if (proof.AsSpan().StartsWith(png)) { return "image/png"; }
        if (proof.Length > 4 && proof[0] == 255 && proof[1] == 216 && proof[2] == 255 && proof[^2] == 255 && proof[^1] == 217)
        {
            return "image/jpeg";
        }
        throw new AdministrationException("deposit.invalid_proof");
    }

    private static AdministrationException MissingDeposit() => new("deposit.not_found", AdministrationError.NotFound);
    private sealed class DepositRow
    {
        public long Sequence { get; init; }
        public Guid UnitId { get; init; }
        public Guid SubmittedBy { get; init; }
        public Guid Id { get; init; }
        public required string UnitCode { get; init; }
        public long AmountCentavos { get; init; }
        public required string Bank { get; init; }
        public required string Reference { get; init; }
        public DateTimeOffset SubmittedAt { get; init; }
        public bool? Approved { get; init; }
        public string? RejectionReason { get; init; }
        public DateTimeOffset? DecidedAt { get; init; }
        public DateOnly? StatementOn { get; init; }
        public string? StatementReference { get; init; }
        public DateTimeOffset? CorrectedAt { get; init; }
    }
}
