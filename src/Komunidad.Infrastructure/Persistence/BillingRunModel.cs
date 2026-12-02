using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class BillingRunModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var runs = model.Entity<BillingRun>();
        runs.ToTable("billing_runs", table =>
        {
            table.HasCheckConstraint("ck_billing_run_period", "isfinite(due_on) AND period = date_trunc('month', due_on::timestamp)::date");
            table.HasCheckConstraint("ck_billing_run_review_hash", "review_hash ~ '^[0-9a-f]{64}$'");
            table.HasCheckConstraint("ck_billing_run_totals",
                $"unit_count > 0 AND entry_count >= unit_count AND total_centavos BETWEEN 0 AND {BillingRun.MaxTotalCentavos}");
        });
        runs.HasKey(x => new { x.TenantId, x.Id });
        runs.Property(x => x.TenantId).HasColumnName("tenant_id");
        runs.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        runs.Property(x => x.Period).HasColumnName("period");
        runs.Property(x => x.DueOn).HasColumnName("due_on");
        runs.Property(x => x.SettingsSnapshotId).HasColumnName("settings_snapshot_id");
        runs.Property(x => x.ReviewHash).HasColumnName("review_hash").HasMaxLength(64);
        runs.Property(x => x.PostedBy).HasColumnName("posted_by");
        runs.Property(x => x.PostedAt).HasColumnName("posted_at");
        runs.Property(x => x.UnitCount).HasColumnName("unit_count");
        runs.Property(x => x.EntryCount).HasColumnName("entry_count");
        runs.Property(x => x.TotalCentavos).HasColumnName("total_centavos");
        runs.HasIndex(x => new { x.TenantId, x.Period }).IsUnique();
        runs.HasOne<SettingSnapshot>().WithMany().HasForeignKey(x => new { x.TenantId, x.SettingsSnapshotId })
            .OnDelete(DeleteBehavior.Restrict);
        runs.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var deliveries = model.Entity<StatementDelivery>();
        deliveries.ToTable("statement_deliveries");
        deliveries.HasKey(x => new { x.TenantId, x.RunId, x.UnitId });
        deliveries.Property(x => x.TenantId).HasColumnName("tenant_id");
        deliveries.Property(x => x.RunId).HasColumnName("run_id");
        deliveries.Property(x => x.UnitId).HasColumnName("unit_id");
        deliveries.Property(x => x.GrantId).HasColumnName("grant_id");
        deliveries.Property(x => x.RecipientId).HasColumnName("recipient_id");
        deliveries.Property(x => x.OccupancyId).HasColumnName("occupancy_id");
        deliveries.Property(x => x.DeliveredBy).HasColumnName("delivered_by");
        deliveries.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
        deliveries.HasOne<BillingRun>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.RunId }).OnDelete(DeleteBehavior.Restrict);
        deliveries.HasOne<UnitGrant>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.GrantId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        deliveries.HasOne<UnitOccupancy>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.OccupancyId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        deliveries.HasIndex(x => new { x.TenantId, x.RecipientId, x.DeliveredAt });
        deliveries.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var entries = model.Entity<DuesChargeEntry>();
        entries.ToTable("dues_charge_entries", table =>
        {
            table.HasCheckConstraint("ck_dues_charge_quantity", "quantity > 0 AND quantity < 10000000000");
            table.HasCheckConstraint("ck_dues_charge_amount", $"amount_centavos BETWEEN 0 AND {BillingRate.MaxCentavos}");
        });
        entries.HasKey(x => new { x.TenantId, x.Id });
        entries.Property(x => x.TenantId).HasColumnName("tenant_id");
        entries.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entries.Property(x => x.BillingRunId).HasColumnName("billing_run_id");
        entries.Property(x => x.UnitId).HasColumnName("unit_id");
        entries.Property(x => x.SpaceId).HasColumnName("space_id");
        entries.Property(x => x.RateId).HasColumnName("rate_id");
        entries.Property(x => x.Quantity).HasColumnName("quantity").HasPrecision(14, 4);
        entries.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        entries.Property(x => x.DeveloperLiable).HasColumnName("developer_liable").HasDefaultValue(false);
        entries.HasIndex(x => new { x.TenantId, x.BillingRunId, x.UnitId }).IsUnique().HasFilter("space_id IS NULL");
        entries.HasIndex(x => new { x.TenantId, x.BillingRunId, x.UnitId, x.SpaceId }).IsUnique().HasFilter("space_id IS NOT NULL");
        entries.HasOne<BillingRun>().WithMany().HasForeignKey(x => new { x.TenantId, x.BillingRunId }).OnDelete(DeleteBehavior.Restrict);
        entries.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        entries.HasOne<BillingRate>().WithMany().HasForeignKey(x => new { x.TenantId, x.RateId }).OnDelete(DeleteBehavior.Restrict);
        entries.HasOne<BillableSpace>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.SpaceId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entries.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var reversals = model.Entity<DuesReversal>();
        reversals.ToTable("dues_reversals", table =>
        {
            table.HasCheckConstraint("ck_dues_reversal_amount", $"amount_centavos BETWEEN {-BillingRate.MaxCentavos} AND 0");
            table.HasCheckConstraint("ck_dues_reversal_details", "length(btrim(reason)) > 0 AND isfinite(effective_on)");
        });
        reversals.HasKey(x => new { x.TenantId, x.Id });
        reversals.Property(x => x.TenantId).HasColumnName("tenant_id");
        reversals.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        reversals.Property(x => x.UnitId).HasColumnName("unit_id");
        reversals.Property(x => x.ChargeId).HasColumnName("charge_id");
        reversals.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        reversals.Property(x => x.EffectiveOn).HasColumnName("effective_on");
        reversals.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(240);
        reversals.Property(x => x.PostedBy).HasColumnName("posted_by");
        reversals.Property(x => x.PostedAt).HasColumnName("posted_at");
        reversals.HasIndex(x => new { x.TenantId, x.ChargeId }).IsUnique();
        reversals.HasIndex(x => new { x.TenantId, x.UnitId, x.EffectiveOn });
        reversals.HasOne<DuesChargeEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.ChargeId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        reversals.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
