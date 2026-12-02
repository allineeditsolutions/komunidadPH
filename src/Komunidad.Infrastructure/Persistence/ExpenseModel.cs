using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class ExpenseModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var e = model.Entity<AssociationExpense>();
        e.ToTable("association_expenses", table =>
        {
            table.HasCheckConstraint("ck_expense_amount", $"amount_centavos BETWEEN 1 AND {AssociationExpense.MaxCentavos} AND approval_limit_centavos BETWEEN 0 AND {AssociationExpense.MaxCentavos}");
            table.HasCheckConstraint("ck_expense_details", """
                isfinite(expense_on) AND length(btrim(payee)) > 0 AND fund IN ('Operating', 'Reserve')
                AND category IN ('Security', 'Garbage collection', 'Streetlights and power', 'Admin and office',
                    'Repairs and maintenance', 'Reserve contribution', 'Capital project')
                """);
            table.HasCheckConstraint("ck_expense_evidence", $$"""
                octet_length(evidence) BETWEEN 1 AND {{AssociationExpense.MaxEvidenceBytes}} AND
                evidence_type IN ('image/png', 'image/jpeg', 'application/pdf') AND evidence_sha256 ~ '^[a-f0-9]{64}$'
                """);
            table.HasCheckConstraint("ck_expense_decision", """
                (approved IS NULL AND decided_by IS NULL AND decided_at IS NULL AND decision_reason IS NULL)
                OR (approved IS NOT NULL AND decided_by IS NOT NULL AND decided_at IS NOT NULL AND decided_at >= submitted_at
                    AND ((approved AND decision_reason IS NULL) OR (NOT approved AND decision_reason IS NOT NULL AND length(btrim(decision_reason)) > 0)))
                """);
        });
        e.HasKey(x => new { x.TenantId, x.Id });
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        e.Property(x => x.ExpenseOn).HasColumnName("expense_on");
        e.Property(x => x.Category).HasColumnName("category").HasMaxLength(40);
        e.Property(x => x.Fund).HasColumnName("fund").HasMaxLength(12);
        e.Property(x => x.Payee).HasColumnName("payee").HasMaxLength(120);
        e.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        e.Property(x => x.ApprovalLimitCentavos).HasColumnName("approval_limit_centavos");
        e.Property(x => x.SubmittedBy).HasColumnName("submitted_by");
        e.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
        e.Property(x => x.Evidence).HasColumnName("evidence");
        e.Property(x => x.EvidenceType).HasColumnName("evidence_type").HasMaxLength(16);
        e.Property(x => x.EvidenceSha256).HasColumnName("evidence_sha256").HasMaxLength(64);
        e.Property(x => x.Approved).HasColumnName("approved");
        e.Property(x => x.DecidedBy).HasColumnName("decided_by");
        e.Property(x => x.DecidedAt).HasColumnName("decided_at");
        e.Property(x => x.DecisionReason).HasColumnName("decision_reason").HasMaxLength(240);
        e.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        e.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
