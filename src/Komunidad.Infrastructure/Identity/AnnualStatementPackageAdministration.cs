using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<AnnualStatementPackagePage> ListAnnualStatementPackagesAsync(int year, Guid reconciliationId, long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireFinanceReportsAsync(now, ct);
        var revision = await ReadSignedReconciliationAsync(year, reconciliationId, ct);
        const int limit = 20;
        var rows = await database.AnnualStatementPackages.AsNoTracking()
            .Where(x => x.ReconciliationId == revision.Id && (before == null || x.Sequence < before))
            .OrderByDescending(x => x.Sequence).Take(limit + 1)
            .Select(x => new { x.Sequence, Item = new AnnualStatementPackageItem(x.Id, x.PreparedAt, x.Certification != null, x.AuditReport != null) })
            .ToListAsync(ct);
        return new AnnualStatementPackagePage(await CanPackageReconciliationAsync(revision, now, ct), rows.Take(limit).Select(x => x.Item).ToList(),
            rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task SaveAnnualStatementPackageAsync(int year, Guid reconciliationId, SaveAnnualStatementPackage request, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || !ValidStatementPdf(request.Statement) ||
            (request.Certification is not null && !ValidStatementPdf(request.Certification)) ||
            (request.AuditReport is not null && !ValidStatementPdf(request.AuditReport)))
        {
            throw new AdministrationException("annual_package.invalid_pdf");
        }
        var statementHash = StatementDocumentHash(request.Statement);
        var certificationHash = StatementDocumentHash(request.Certification);
        var auditHash = StatementDocumentHash(request.AuditReport);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var officer = await RequireReconciliationRoleAsync(RolePermissions.AnnualReconciliationSubmit, now, ct);
        var revision = await ReadSignedReconciliationAsync(year, reconciliationId, ct);
        var existing = await database.AnnualStatementPackages.AsNoTracking().Where(x => x.Id == request.Id)
            .Select(x => new { x.ReconciliationId, x.PreparedBy, x.StatementSha256, x.CertificationSha256, x.AuditReportSha256 }).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (existing.ReconciliationId == revision.Id && existing.PreparedBy == officer && existing.StatementSha256 == statementHash &&
                existing.CertificationSha256 == certificationHash && existing.AuditReportSha256 == auditHash) { return; }
            throw new AdministrationException("annual_package.conflict", AdministrationError.Conflict);
        }
        if (!await CanPackageReconciliationAsync(revision, now, ct))
        {
            throw new AdministrationException("annual_package.stale", AdministrationError.Conflict);
        }
        var name = await database.Associations.Where(x => x.TenantId == revision.TenantId).Select(x => x.Name).SingleAsync(ct);
        database.AnnualStatementPackages.Add(new AnnualStatementPackage(revision.TenantId, request.Id, revision.Id, name, officer, now,
            request.Statement, statementHash!, request.Certification, certificationHash, request.AuditReport, auditHash));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<AnnualStatementPackageFile> DownloadAnnualStatementPackageAsync(int year, Guid reconciliationId, Guid packageId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await RequireFinanceReportsAsync(clock.GetUtcNow(), ct);
        var revision = await ReadSignedReconciliationAsync(year, reconciliationId, ct);
        var package = await database.AnnualStatementPackages.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == packageId && x.ReconciliationId == revision.Id, ct)
            ?? throw new AdministrationException("annual_package.not_found", AdministrationError.NotFound);
        var ledger = ReadLedger(revision);
        var expenses = new StringBuilder("Calendar year,Fund,Category,Approved expenses PHP\r\n");
        foreach (var row in ledger.Expenses)
        {
            expenses.Append(CultureInfo.InvariantCulture,
                $"{year},{FinanceCsvCell(row.Fund)},{FinanceCsvCell(row.Category)},{row.AmountCentavos / 100m:F2}\r\n");
        }
        expenses.Append(CultureInfo.InvariantCulture,
            $"{year},,Total,{ledger.Expenses.Sum(x => (decimal)x.AmountCentavos) / 100m:F2}\r\n");
        return new AnnualStatementPackageFile(year, package.Id, package.TenantId, package.AssociationName, revision.Id, revision.LedgerSha256,
            revision.DecisionReference!, revision.DecidedAt!.Value, package.PreparedAt, package.Statement, package.Certification, package.AuditReport,
            RenderReconciliationCsv(package.AssociationName, revision, ledger), expenses.ToString());
    }

    private async Task<bool> CanPackageReconciliationAsync(AnnualReconciliation revision, DateTimeOffset now, CancellationToken ct)
        => !await database.AnnualReconciliations.AnyAsync(x => x.Year == revision.Year && x.Outcome == "Signed" && x.Sequence > revision.Sequence, ct) &&
            (await ReadReconciliationLedgerAsync(revision.Year, now, ct)).Hash == revision.LedgerSha256;

    private static bool ValidStatementPdf(byte[]? value)
        => value is { Length: > 5 and <= AnnualStatementPackage.MaxDocumentBytes } && value.AsSpan().StartsWith("%PDF-"u8);

    private static string? StatementDocumentHash(byte[]? value) => value is null ? null : Convert.ToHexStringLower(SHA256.HashData(value));
}
