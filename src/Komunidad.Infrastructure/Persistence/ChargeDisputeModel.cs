using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class ChargeDisputeModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var disputes = model.Entity<ChargeDispute>();
        disputes.ToTable("charge_disputes", table =>
        {
            table.HasCheckConstraint("ck_charge_dispute_reason", "length(btrim(reason)) > 0");
            table.HasCheckConstraint("ck_charge_dispute_target", """
                (dues_charge_id IS NOT NULL AND dues_charge_id = charge_id AND penalty_entry_id IS NULL)
                OR (penalty_entry_id IS NOT NULL AND penalty_entry_id = charge_id AND dues_charge_id IS NULL)
                """);
            table.HasCheckConstraint("ck_charge_dispute_decision", """
                (waived IS NULL AND decided_by IS NULL AND decided_at IS NULL AND decision_reason IS NULL)
                OR (waived IS NOT NULL AND decided_by IS NOT NULL AND decided_by <> filed_by AND decided_at IS NOT NULL
                    AND decided_at >= filed_at AND decision_reason IS NOT NULL AND length(btrim(decision_reason)) > 0)
                """);
        });
        disputes.HasKey(x => new { x.TenantId, x.ChargeId });
        disputes.Property(x => x.TenantId).HasColumnName("tenant_id");
        disputes.Property(x => x.ChargeId).HasColumnName("charge_id");
        disputes.Property(x => x.UnitId).HasColumnName("unit_id");
        disputes.Property(x => x.DuesChargeId).HasColumnName("dues_charge_id");
        disputes.Property(x => x.PenaltyEntryId).HasColumnName("penalty_entry_id");
        disputes.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        disputes.Property(x => x.FiledBy).HasColumnName("filed_by");
        disputes.Property(x => x.FiledAt).HasColumnName("filed_at");
        disputes.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(240);
        disputes.Property(x => x.Waived).HasColumnName("waived");
        disputes.Property(x => x.DecidedBy).HasColumnName("decided_by");
        disputes.Property(x => x.DecidedAt).HasColumnName("decided_at");
        disputes.Property(x => x.DecisionReason).HasColumnName("decision_reason").HasMaxLength(240);
        disputes.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        disputes.HasOne<DuesChargeEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.DuesChargeId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        disputes.HasOne<PenaltyEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.PenaltyEntryId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        disputes.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
