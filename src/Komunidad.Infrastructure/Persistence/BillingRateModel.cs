using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class BillingRateModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var rates = model.Entity<BillingRate>();
        rates.ToTable("billing_rates", table =>
        {
            table.HasCheckConstraint("ck_billing_rate_target", "target IN ('Unit','Parking','Storage','Other')");
            table.HasCheckConstraint("ck_billing_rate_basis", """
                basis IN ('Flat','PerSqm','PerClass','PerShare') AND
                (basis <> 'PerClass' OR rate_class IS NOT NULL) AND (basis <> 'PerShare' OR target = 'Unit')
                """);
            table.HasCheckConstraint("ck_billing_rate_class", "rate_class ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
            table.HasCheckConstraint("ck_billing_rate_value", $"amount_centavos BETWEEN 0 AND {BillingRate.MaxCentavos} AND isfinite(effective_from)");
            table.HasCheckConstraint("ck_billing_rate_decision", """
                (approved IS NULL AND decided_by IS NULL AND decided_at IS NULL) OR
                (approved IS NOT NULL AND decided_by IS NOT NULL AND decided_at IS NOT NULL AND
                    decided_by <> proposed_by AND decided_at >= proposed_at)
                """);
        });
        rates.HasKey(x => new { x.TenantId, x.Id });
        rates.Property(x => x.TenantId).HasColumnName("tenant_id");
        rates.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        rates.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        rates.Property(x => x.Target).HasColumnName("target").HasConversion<string>().HasMaxLength(16);
        rates.Property(x => x.Basis).HasColumnName("basis").HasConversion<string>().HasMaxLength(16);
        rates.Property(x => x.RateClass).HasColumnName("rate_class").HasMaxLength(64);
        rates.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        rates.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
        rates.Property(x => x.ProposedBy).HasColumnName("proposed_by");
        rates.Property(x => x.ProposedAt).HasColumnName("proposed_at");
        rates.Property(x => x.DecidedBy).HasColumnName("decided_by");
        rates.Property(x => x.DecidedAt).HasColumnName("decided_at");
        rates.Property(x => x.Approved).HasColumnName("approved");
        rates.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        rates.HasIndex(x => new { x.TenantId, x.Target, x.EffectiveFrom }).IsUnique()
            .HasFilter("approved IS DISTINCT FROM FALSE AND rate_class IS NULL");
        rates.HasIndex(x => new { x.TenantId, x.Target, x.RateClass, x.EffectiveFrom }).IsUnique()
            .HasFilter("approved IS DISTINCT FROM FALSE AND rate_class IS NOT NULL");
        rates.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        rates.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var evidence = model.Entity<BillingRateResolution>();
        evidence.ToTable("billing_rate_resolutions", table =>
        {
            table.HasCheckConstraint("ck_billing_resolution_content",
                $"octet_length(content) BETWEEN 6 AND {SettingResolution.MaxBytes} AND substring(content FROM 1 FOR 5) = decode('255044462d', 'hex')");
            table.HasCheckConstraint("ck_billing_resolution_hash", "sha256 = encode(sha256(content), 'hex')");
        });
        evidence.HasKey(x => new { x.TenantId, x.RateId });
        evidence.Property(x => x.TenantId).HasColumnName("tenant_id");
        evidence.Property(x => x.RateId).HasColumnName("rate_id");
        evidence.Property(x => x.Content).HasColumnName("content").HasColumnType("bytea");
        evidence.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        evidence.HasOne<BillingRate>().WithOne().HasForeignKey<BillingRateResolution>(x => new { x.TenantId, x.RateId })
            .OnDelete(DeleteBehavior.Restrict);
        evidence.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
