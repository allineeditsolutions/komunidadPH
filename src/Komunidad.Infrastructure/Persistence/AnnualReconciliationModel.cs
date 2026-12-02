using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class AnnualReconciliationModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<AnnualReconciliation>();
        row.ToTable("annual_reconciliations", table =>
        {
            table.HasCheckConstraint("ck_annual_reconciliation_shape", """
                year BETWEEN 2000 AND 9999 AND year < extract(year FROM submitted_at AT TIME ZONE 'Asia/Manila')
                AND jsonb_typeof(funds) = 'array' AND jsonb_array_length(funds) = 2
                AND jsonb_typeof(ledger) = 'object' AND ledger_sha256 ~ '^[0-9a-f]{64}$'
                """);
            table.HasCheckConstraint("ck_annual_reconciliation_decision", """
                (outcome IS NULL AND decided_by IS NULL AND decided_at IS NULL AND decision_reference IS NULL)
                OR (outcome IS NOT NULL AND outcome IN ('Signed', 'Returned') AND decided_by IS NOT NULL AND decided_by <> submitted_by
                    AND decided_at IS NOT NULL AND decided_at >= submitted_at AND decision_reference IS NOT NULL
                    AND length(btrim(decision_reference)) > 0)
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.Year).HasColumnName("year");
        row.Property(x => x.Funds).HasColumnName("funds").HasColumnType("jsonb");
        row.Property(x => x.Ledger).HasColumnName("ledger").HasColumnType("jsonb");
        row.Property(x => x.LedgerSha256).HasColumnName("ledger_sha256").HasMaxLength(64);
        row.Property(x => x.SubmittedBy).HasColumnName("submitted_by");
        row.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
        row.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(16);
        row.Property(x => x.DecidedBy).HasColumnName("decided_by");
        row.Property(x => x.DecidedAt).HasColumnName("decided_at");
        row.Property(x => x.DecisionReference).HasColumnName("decision_reference").HasMaxLength(240);
        row.HasIndex(x => new { x.TenantId, x.Year }).IsUnique().HasFilter("outcome IS NULL");
        row.HasIndex(x => new { x.TenantId, x.Year, x.Sequence }).IsUnique();
        row.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
