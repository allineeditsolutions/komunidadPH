using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class AnnualStatementPackageModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<AnnualStatementPackage>();
        row.ToTable("annual_statement_packages", table =>
        {
            table.HasCheckConstraint("ck_annual_package_statement", "octet_length(statement) BETWEEN 6 AND 5242880 AND statement_sha256 = encode(sha256(statement), 'hex')");
            table.HasCheckConstraint("ck_annual_package_certification", """
                (certification IS NULL AND certification_sha256 IS NULL) OR (certification IS NOT NULL AND certification_sha256 IS NOT NULL
                    AND octet_length(certification) BETWEEN 6 AND 5242880 AND certification_sha256 = encode(sha256(certification), 'hex'))
                """);
            table.HasCheckConstraint("ck_annual_package_audit_report", """
                (audit_report IS NULL AND audit_report_sha256 IS NULL) OR (audit_report IS NOT NULL AND audit_report_sha256 IS NOT NULL
                    AND octet_length(audit_report) BETWEEN 6 AND 5242880 AND audit_report_sha256 = encode(sha256(audit_report), 'hex'))
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.ReconciliationId).HasColumnName("reconciliation_id");
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.AssociationName).HasColumnName("association_name").HasMaxLength(200);
        row.Property(x => x.PreparedBy).HasColumnName("prepared_by");
        row.Property(x => x.PreparedAt).HasColumnName("prepared_at");
        row.Property(x => x.Statement).HasColumnName("statement");
        row.Property(x => x.StatementSha256).HasColumnName("statement_sha256").HasMaxLength(64);
        row.Property(x => x.Certification).HasColumnName("certification");
        row.Property(x => x.CertificationSha256).HasColumnName("certification_sha256").HasMaxLength(64);
        row.Property(x => x.AuditReport).HasColumnName("audit_report");
        row.Property(x => x.AuditReportSha256).HasColumnName("audit_report_sha256").HasMaxLength(64);
        row.HasIndex(x => new { x.TenantId, x.ReconciliationId, x.Sequence }).IsUnique();
        row.HasOne<AnnualReconciliation>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.ReconciliationId }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
