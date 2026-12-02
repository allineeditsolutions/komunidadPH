using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class OpeningBalanceModel
{
    public static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var balances = model.Entity<OpeningBalance>();
        balances.ToTable("opening_balances", table =>
        {
            table.HasCheckConstraint("ck_opening_balance_amount", $"amount_centavos BETWEEN {-OpeningBalance.MaxCentavos} AND {OpeningBalance.MaxCentavos}");
            table.HasCheckConstraint("ck_opening_balance_source", "source_row >= 2 AND source_hash ~ '^[0-9a-f]{64}$' AND isfinite(as_of)");
            table.HasCheckConstraint("ck_opening_balance_decision", """
                (decided_at IS NULL AND decided_by IS NULL AND flag_reason IS NULL) OR
                (decided_at IS NOT NULL AND decided_by IS NOT NULL AND decided_at >= submitted_at
                    AND (flag_reason IS NULL OR length(btrim(flag_reason)) > 0))
                """);
        });
        balances.HasKey(x => new { x.TenantId, x.Id });
        balances.HasAlternateKey(x => new { x.TenantId, x.UnitId, x.Id });
        balances.Property(x => x.TenantId).HasColumnName("tenant_id");
        balances.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        balances.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        balances.Property(x => x.UnitId).HasColumnName("unit_id");
        balances.Property(x => x.ImportId).HasColumnName("import_id");
        balances.Property(x => x.SourceRow).HasColumnName("source_row");
        balances.Property(x => x.SourceHash).HasColumnName("source_hash").HasMaxLength(64);
        balances.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        balances.Property(x => x.AsOf).HasColumnName("as_of");
        balances.Property(x => x.SubmittedBy).HasColumnName("submitted_by");
        balances.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
        balances.Property(x => x.DecidedBy).HasColumnName("decided_by");
        balances.Property(x => x.DecidedAt).HasColumnName("decided_at");
        balances.Property(x => x.FlagReason).HasColumnName("flag_reason").HasMaxLength(240);
        balances.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        balances.HasIndex(x => new { x.TenantId, x.UnitId }).IsUnique().HasFilter("flag_reason IS NULL");
        balances.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        balances.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var entries = model.Entity<UnitOpeningEntry>();
        entries.ToTable("unit_opening_entries");
        entries.HasKey(x => new { x.TenantId, x.UnitId });
        entries.Property(x => x.TenantId).HasColumnName("tenant_id");
        entries.Property(x => x.UnitId).HasColumnName("unit_id");
        entries.Property(x => x.OpeningBalanceId).HasColumnName("opening_balance_id");
        entries.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        entries.Property(x => x.AsOf).HasColumnName("as_of");
        entries.Property(x => x.PostedAt).HasColumnName("posted_at");
        entries.HasOne<OpeningBalance>().WithOne().HasForeignKey<UnitOpeningEntry>(x => new { x.TenantId, x.UnitId, x.OpeningBalanceId })
            .HasPrincipalKey<OpeningBalance>(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entries.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
