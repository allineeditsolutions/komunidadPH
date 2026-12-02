namespace Komunidad.Domain.Tenancy;

public sealed class AnnualStatementPackage
{
    public const int MaxDocumentBytes = 5 * 1024 * 1024;
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid ReconciliationId { get; private set; }
    public long Sequence { get; private set; }
    public string AssociationName { get; private set; } = "";
    public Guid PreparedBy { get; private set; }
    public DateTimeOffset PreparedAt { get; private set; }
    public byte[] Statement { get; private set; } = [];
    public string StatementSha256 { get; private set; } = "";
    public byte[]? Certification { get; private set; }
    public string? CertificationSha256 { get; private set; }
    public byte[]? AuditReport { get; private set; }
    public string? AuditReportSha256 { get; private set; }

    private AnnualStatementPackage() { }

    public AnnualStatementPackage(Guid tenantId, Guid id, Guid reconciliation, string name, Guid officer, DateTimeOffset now,
        byte[] statement, string statementHash, byte[]? certification, string? certificationHash, byte[]? auditReport, string? auditReportHash)
    {
        (TenantId, Id, ReconciliationId, AssociationName, PreparedBy, PreparedAt) = (tenantId, id, reconciliation, name, officer, now);
        (Statement, StatementSha256) = (statement, statementHash);
        (Certification, CertificationSha256) = (certification, certificationHash);
        (AuditReport, AuditReportSha256) = (auditReport, auditReportHash);
    }
}
