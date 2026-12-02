using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class PenaltyModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var runs = model.Entity<PenaltyRun>();
        runs.ToTable("penalty_runs", table =>
        {
            table.HasCheckConstraint("ck_penalty_run_period",
                "isfinite(assessed_on) AND period = date_trunc('month', assessed_on::timestamp)::date");
            table.HasCheckConstraint("ck_penalty_run_review", "review_hash ~ '^[0-9a-f]{64}$' AND monthly_percent BETWEEN 1 AND 100");
            table.HasCheckConstraint("ck_penalty_run_total", $"entry_count > 0 AND total_centavos BETWEEN 1 AND {BillingRun.MaxTotalCentavos}");
        });
        runs.HasKey(x => new { x.TenantId, x.Id });
        runs.Property(x => x.TenantId).HasColumnName("tenant_id");
        runs.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        runs.Property(x => x.Period).HasColumnName("period");
        runs.Property(x => x.AssessedOn).HasColumnName("assessed_on");
        runs.Property(x => x.SettingsSnapshotId).HasColumnName("settings_snapshot_id");
        runs.Property(x => x.ReviewHash).HasColumnName("review_hash").HasMaxLength(64);
        runs.Property(x => x.MonthlyPercent).HasColumnName("monthly_percent");
        runs.Property(x => x.EntryCount).HasColumnName("entry_count");
        runs.Property(x => x.TotalCentavos).HasColumnName("total_centavos");
        runs.Property(x => x.PostedBy).HasColumnName("posted_by");
        runs.Property(x => x.PostedAt).HasColumnName("posted_at");
        runs.HasIndex(x => new { x.TenantId, x.Period }).IsUnique();
        runs.HasOne<SettingSnapshot>().WithMany().HasForeignKey(x => new { x.TenantId, x.SettingsSnapshotId }).OnDelete(DeleteBehavior.Restrict);
        runs.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var entries = model.Entity<PenaltyEntry>();
        entries.ToTable("penalty_entries", table =>
            table.HasCheckConstraint("ck_penalty_entry_amount", $"amount_centavos BETWEEN 1 AND principal_centavos AND principal_centavos <= {BillingRate.MaxCentavos}"));
        entries.HasKey(x => new { x.TenantId, x.Id });
        entries.Property(x => x.TenantId).HasColumnName("tenant_id");
        entries.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entries.Property(x => x.RunId).HasColumnName("run_id");
        entries.Property(x => x.UnitId).HasColumnName("unit_id");
        entries.Property(x => x.ChargeId).HasColumnName("charge_id");
        entries.Property(x => x.PrincipalCentavos).HasColumnName("principal_centavos");
        entries.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        entries.HasIndex(x => new { x.TenantId, x.RunId, x.ChargeId }).IsUnique();
        entries.HasOne<PenaltyRun>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.RunId }).OnDelete(DeleteBehavior.Restrict);
        entries.HasOne<DuesChargeEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.ChargeId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entries.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var credits = model.Entity<PenaltyCredit>();
        credits.ToTable("penalty_credits", table => table.HasCheckConstraint("ck_penalty_credit",
            $"amount_centavos BETWEEN -{BillingRate.MaxCentavos} AND -1 AND length(btrim(reason)) > 0 AND isfinite(effective_on)"));
        credits.HasKey(x => new { x.TenantId, x.Id });
        credits.Property(x => x.TenantId).HasColumnName("tenant_id");
        credits.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        credits.Property(x => x.PenaltyEntryId).HasColumnName("penalty_entry_id");
        credits.Property(x => x.UnitId).HasColumnName("unit_id");
        credits.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        credits.Property(x => x.EffectiveOn).HasColumnName("effective_on");
        credits.Property(x => x.PostedBy).HasColumnName("posted_by");
        credits.Property(x => x.PostedAt).HasColumnName("posted_at");
        credits.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(240);
        credits.Property(x => x.IsWaiver).HasColumnName("is_waiver");
        credits.HasIndex(x => new { x.TenantId, x.PenaltyEntryId }).IsUnique();
        credits.HasOne<PenaltyEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.PenaltyEntryId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        credits.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
