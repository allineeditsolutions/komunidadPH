using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    private static readonly JsonSerializerOptions ReconciliationJson = new(JsonSerializerOptions.Web);

    public async Task<AnnualReconciliationStatus> ReadAnnualReconciliationAsync(int year, long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireFinanceReportsAsync(now, ct);
        var (ledger, _, hash) = await ReadReconciliationLedgerAsync(year, now, ct);
        const int limit = 20;
        var rows = await database.AnnualReconciliations.AsNoTracking().Where(x => x.Year == year && (before == null || x.Sequence < before))
            .OrderByDescending(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        var revisions = rows.Take(limit).Select(x => new AnnualReconciliationItem(x.Id, x.SubmittedBy, x.SubmittedAt,
            x.Outcome, x.DecidedAt, x.DecisionReference, x.LedgerSha256 == hash, ReadFunds(x), ReadLedger(x))).ToList();
        return new AnnualReconciliationStatus(year, hash, ledger, revisions, rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task SubmitAnnualReconciliationAsync(int year, SubmitAnnualReconciliation request, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || request.Funds is not { Count: 2 } ||
            request.Funds.Any(x => x is null || !AssociationExpense.Funds.Contains(x.Fund)) ||
            request.Funds.Select(x => x!.Fund).Distinct().Count() != AssociationExpense.Funds.Count)
        {
            throw InvalidReconciliation();
        }
        var funds = request.Funds.Select(x => NormalizeFund(x!)).OrderBy(x => x.Fund, StringComparer.Ordinal).ToList();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireReconciliationRoleAsync(RolePermissions.AnnualReconciliationSubmit, now, ct);
        var existing = await database.AnnualReconciliations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, ct);
        if (existing is not null)
        {
            if (existing.Year == year && existing.SubmittedBy == user && existing.LedgerSha256 == request.LedgerSha256 &&
                ReadFunds(existing).SequenceEqual(funds)) { return; }
            throw ReconciliationConflict();
        }
        if (await database.AnnualReconciliations.AnyAsync(x => x.Year == year && x.Outcome == null, ct)) { throw ReconciliationConflict(); }

        var (ledger, serialized, hash) = await ReadReconciliationLedgerAsync(year, now, ct);
        if (request.LedgerSha256 != hash) { throw LedgerChanged(); }
        if (funds.Sum(x => (decimal)x.CollectionsCentavos!.Value) != ledger.NetCollectionsCentavos || funds.Any(fund =>
                (decimal)fund.OpeningCentavos!.Value + fund.CollectionsCentavos!.Value + fund.OtherMovementCentavos!.Value -
                    ledger.Expenses.Where(x => x.Fund == fund.Fund).Sum(x => (decimal)x.AmountCentavos) != fund.VerifiedClosingCentavos))
        {
            throw new AdministrationException("annual_reconciliation.unbalanced");
        }
        database.AnnualReconciliations.Add(new AnnualReconciliation(database.CurrentTenantId!.Value, request.Id, year,
            JsonSerializer.Serialize(funds, ReconciliationJson), serialized, hash, user, now));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task DecideAnnualReconciliationAsync(int year, Guid id, DecideAnnualReconciliation request, CancellationToken ct)
    {
        var reference = CleanReference(request.Reference);
        if (request.Outcome is not ("Signed" or "Returned") || reference is null) { throw InvalidReconciliation(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireReconciliationRoleAsync(RolePermissions.AnnualReconciliationDecide, now, ct);
        var revision = await database.AnnualReconciliations.SingleOrDefaultAsync(x => x.Year == year && x.Id == id, ct) ?? throw ReconciliationNotFound();
        if (revision.SubmittedBy == user) { throw Denied(); }
        if (revision.Outcome is not null)
        {
            if (revision.Outcome == request.Outcome && revision.DecidedBy == user && revision.DecisionReference == reference) { return; }
            throw ReconciliationConflict();
        }
        if (request.Outcome == "Signed" && (await ReadReconciliationLedgerAsync(year, now, ct)).Hash != revision.LedgerSha256)
        {
            throw LedgerChanged();
        }
        revision.Decide(request.Outcome, reference, user, now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<AnnualReconciliationFile> DownloadAnnualReconciliationAsync(int year, Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await RequireFinanceReportsAsync(clock.GetUtcNow(), ct);
        var revision = await ReadSignedReconciliationAsync(year, id, ct);
        var association = await database.Associations.Select(x => x.Name).SingleAsync(ct);
        return new AnnualReconciliationFile(year, RenderReconciliationCsv(association, revision, ReadLedger(revision)));
    }

    private static string RenderReconciliationCsv(string association, AnnualReconciliation revision, AnnualReconciliationLedger ledger)
    {
        var csv = new StringBuilder("Association,Calendar year,Revision,Submitted by,Submitted at,Signed by,Signed at,Board reference,Ledger SHA-256,Fund,Opening PHP,Allocated net collections PHP,Approved expenses PHP,Other movement PHP,Verified closing PHP,Source reference,Adjustment note\r\n");
        foreach (var fund in ReadFunds(revision))
        {
            var expenses = ledger.Expenses.Where(x => x.Fund == fund.Fund).Sum(x => (decimal)x.AmountCentavos);
            csv.Append(CultureInfo.InvariantCulture,
                $"{FinanceCsvCell(association)},{revision.Year},{revision.Id},{revision.SubmittedBy},{revision.SubmittedAt:O},{revision.DecidedBy},{revision.DecidedAt:O},{FinanceCsvCell(revision.DecisionReference!)},{revision.LedgerSha256},{fund.Fund},{fund.OpeningCentavos / 100m:F2},{fund.CollectionsCentavos / 100m:F2},{expenses / 100m:F2},{fund.OtherMovementCentavos / 100m:F2},{fund.VerifiedClosingCentavos / 100m:F2},{FinanceCsvCell(fund.SourceReference!)},{FinanceCsvCell(fund.AdjustmentNote ?? "")}\r\n");
        }
        return csv.ToString();
    }

    private async Task<AnnualReconciliation> ReadSignedReconciliationAsync(int year, Guid id, CancellationToken ct)
        => await database.AnnualReconciliations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Year == year && x.Id == id && x.Outcome == "Signed", ct) ?? throw ReconciliationNotFound();

    private async Task<(AnnualReconciliationLedger Ledger, string Serialized, string Hash)> ReadReconciliationLedgerAsync(int year,
        DateTimeOffset now, CancellationToken ct)
    {
        if (year < 2000 || year >= PlanToday(now).Year) { throw new AdministrationException("annual_reconciliation.closed_year_required"); }
        var activity = await ReadAnnualActivityCoreAsync(year, now, ct);
        var ledger = new AnnualReconciliationLedger(activity.NetCollectionsCentavos, activity.Months, activity.Expenses);
        var serialized = JsonSerializer.Serialize(ledger, ReconciliationJson);
        return (ledger, serialized, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(serialized))));
    }

    private async Task<Guid> RequireReconciliationRoleAsync(string permission, DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct)).Any(role => RolePermissions.Grants(role, permission))) { throw Denied(); }
        return user;
    }

    private static AnnualFundInput NormalizeFund(AnnualFundInput fund)
    {
        var source = CleanReference(fund.SourceReference);
        var note = CleanReference(fund.AdjustmentNote);
        if (source is null || (fund.OtherMovementCentavos != 0 && note is null) ||
            new[] { fund.OpeningCentavos, fund.CollectionsCentavos, fund.OtherMovementCentavos, fund.VerifiedClosingCentavos }
                .Any(amount => amount is null or < -BillingRun.MaxTotalCentavos or > BillingRun.MaxTotalCentavos))
        {
            throw InvalidReconciliation();
        }
        return fund with { SourceReference = source, AdjustmentNote = note };
    }

    private static string? CleanReference(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) { return null; }
        if (text.Length > 240 || text.Any(char.IsControl)) { throw InvalidReconciliation(); }
        return text;
    }

    private static List<AnnualFundInput> ReadFunds(AnnualReconciliation revision)
        => JsonSerializer.Deserialize<List<AnnualFundInput>>(revision.Funds, ReconciliationJson)!;
    private static AnnualReconciliationLedger ReadLedger(AnnualReconciliation revision)
        => JsonSerializer.Deserialize<AnnualReconciliationLedger>(revision.Ledger, ReconciliationJson)!;
    private static AdministrationException InvalidReconciliation() => new("annual_reconciliation.invalid");
    private static AdministrationException ReconciliationNotFound() => new("annual_reconciliation.not_found", AdministrationError.NotFound);
    private static AdministrationException ReconciliationConflict() => new("annual_reconciliation.conflict", AdministrationError.Conflict);
    private static AdministrationException LedgerChanged() => new("annual_reconciliation.ledger_changed", AdministrationError.Conflict);
}
