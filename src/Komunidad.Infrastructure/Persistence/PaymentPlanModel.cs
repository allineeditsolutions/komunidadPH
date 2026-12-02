using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class PaymentPlanModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var plans = model.Entity<PaymentPlan>();
        plans.ToTable("payment_plans", table =>
        {
            table.HasCheckConstraint("ck_payment_plan_terms",
                $"months IN (3, 6, 12) AND total_centavos BETWEEN months AND {BillingRun.MaxTotalCentavos} AND isfinite(first_due_on)");
            table.HasCheckConstraint("ck_payment_plan_response", """
                (accepted_at IS NULL OR (withdrawn_at IS NULL AND accepted_at >= offered_at))
                AND ((withdrawn_at IS NULL AND withdrawn_by IS NULL) OR (withdrawn_at >= offered_at AND withdrawn_by IS NOT NULL AND withdrawn_at IS NOT NULL))
                """);
        });
        plans.HasKey(x => new { x.TenantId, x.Id });
        plans.Property(x => x.TenantId).HasColumnName("tenant_id");
        plans.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        plans.Property(x => x.UnitId).HasColumnName("unit_id");
        plans.Property(x => x.OwnerGrantId).HasColumnName("owner_grant_id");
        plans.Property(x => x.OwnerId).HasColumnName("owner_id");
        plans.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        plans.Property(x => x.TotalCentavos).HasColumnName("total_centavos");
        plans.Property(x => x.Months).HasColumnName("months");
        plans.Property(x => x.FirstDueOn).HasColumnName("first_due_on");
        plans.Property(x => x.OfferedBy).HasColumnName("offered_by");
        plans.Property(x => x.OfferedAt).HasColumnName("offered_at");
        plans.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        plans.Property(x => x.WithdrawnBy).HasColumnName("withdrawn_by");
        plans.Property(x => x.WithdrawnAt).HasColumnName("withdrawn_at");
        plans.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        plans.HasIndex(x => new { x.TenantId, x.UnitId }).IsUnique().HasFilter("withdrawn_at IS NULL AND accepted_at IS NULL");
        plans.HasOne<UnitGrant>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.OwnerGrantId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        plans.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
