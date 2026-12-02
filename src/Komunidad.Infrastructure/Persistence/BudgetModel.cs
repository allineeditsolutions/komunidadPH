using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class BudgetModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var budgets = model.Entity<AnnualBudget>();
        budgets.ToTable("annual_budgets", table =>
        {
            table.HasCheckConstraint("ck_annual_budget_shape",
                "year BETWEEN 2000 AND 2100 AND jsonb_typeof(lines) = 'array' AND jsonb_array_length(lines) BETWEEN 1 AND 14");
            table.HasCheckConstraint("ck_annual_budget_decision", $$"""
                (approved IS NULL AND decided_by IS NULL AND decided_at IS NULL
                    AND resolution IS NULL AND resolution_sha256 IS NULL AND decline_reason IS NULL)
                OR (approved IS NOT NULL AND decided_by IS NOT NULL AND decided_by <> proposed_by
                    AND decided_at IS NOT NULL AND decided_at >= proposed_at AND (
                        (approved AND resolution IS NOT NULL AND octet_length(resolution) BETWEEN 1 AND {{SettingResolution.MaxBytes}}
                            AND resolution_sha256 IS NOT NULL AND resolution_sha256 ~ '^[0-9a-f]{64}$' AND decline_reason IS NULL)
                        OR (NOT approved AND resolution IS NULL AND resolution_sha256 IS NULL
                            AND decline_reason IS NOT NULL AND length(btrim(decline_reason)) > 0)))
                """);
        });
        budgets.HasKey(x => new { x.TenantId, x.Id });
        budgets.Property(x => x.TenantId).HasColumnName("tenant_id");
        budgets.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        budgets.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        budgets.Property(x => x.Year).HasColumnName("year");
        budgets.Property(x => x.Lines).HasColumnName("lines").HasColumnType("jsonb");
        budgets.Property(x => x.ProposedBy).HasColumnName("proposed_by");
        budgets.Property(x => x.ProposedAt).HasColumnName("proposed_at");
        budgets.Property(x => x.Approved).HasColumnName("approved");
        budgets.Property(x => x.DecidedBy).HasColumnName("decided_by");
        budgets.Property(x => x.DecidedAt).HasColumnName("decided_at");
        budgets.Property(x => x.Resolution).HasColumnName("resolution");
        budgets.Property(x => x.ResolutionSha256).HasColumnName("resolution_sha256").HasMaxLength(64);
        budgets.Property(x => x.DeclineReason).HasColumnName("decline_reason").HasMaxLength(240);
        budgets.HasIndex(x => new { x.TenantId, x.Year }).IsUnique().HasFilter("approved IS NULL");
        budgets.HasIndex(x => new { x.TenantId, x.Year, x.Sequence }).IsUnique();
        budgets.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
