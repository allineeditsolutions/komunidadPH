using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class SandboxCheckoutModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<SandboxCheckout>();
        row.ToTable("sandbox_checkouts", table =>
        {
            table.HasCheckConstraint("ck_sandbox_checkout_amount", "amount_centavos > 0 AND fee_centavos >= 0 AND amount_centavos <= 9000000000000000 - fee_centavos");
            table.HasCheckConstraint("ck_sandbox_checkout_method", "method = 'qrph'");
            table.HasCheckConstraint("ck_sandbox_checkout_status", """
                (status IN ('Opening', 'Unconfirmed') AND provider_session_id IS NULL AND checkout_url IS NULL)
                OR (status = 'Ready' AND provider_session_id IS NOT NULL AND checkout_url IS NOT NULL)
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.UnitId).HasColumnName("unit_id");
        row.Property(x => x.PayerId).HasColumnName("payer_id");
        row.Property(x => x.Method).HasColumnName("method").HasMaxLength(16);
        row.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        row.Property(x => x.FeeCentavos).HasColumnName("fee_centavos");
        row.Property(x => x.FeeScheduleVersion).HasColumnName("fee_schedule_version").HasMaxLength(120);
        row.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        row.Property(x => x.Status).HasColumnName("status").HasMaxLength(16);
        row.Property(x => x.ProviderSessionId).HasColumnName("provider_session_id").HasMaxLength(100);
        row.Property(x => x.CheckoutUrl).HasColumnName("checkout_url").HasMaxLength(2048);
        row.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
