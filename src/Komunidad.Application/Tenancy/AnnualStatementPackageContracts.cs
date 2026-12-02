namespace Komunidad.Application.Tenancy;

public sealed record SaveAnnualStatementPackage(Guid Id, byte[] Statement, byte[]? Certification, byte[]? AuditReport);
public sealed record AnnualStatementPackageItem(Guid Id, DateTimeOffset PreparedAt, bool HasCertification, bool HasAuditReport);
public sealed record AnnualStatementPackagePage(bool IsCurrent, IReadOnlyList<AnnualStatementPackageItem> Items, long? NextCursor);
public sealed record AnnualStatementPackageFile(int Year, Guid PackageId, Guid AssociationId, string AssociationName,
    Guid ReconciliationId, string LedgerSha256, string BoardReference, DateTimeOffset SignedAt, DateTimeOffset PreparedAt,
    byte[] Statement, byte[]? Certification, byte[]? AuditReport, string ReconciliationCsv, string ExpensesCsv);
