using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class OfficePaymentModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var payments = model.Entity<OfficePayment>();
        payments.ToTable("office_payments", table =>
        {
            table.HasCheckConstraint("ck_office_payment_amount", $"amount_centavos BETWEEN 1 AND {OfficePayment.MaxCentavos}");
            table.HasCheckConstraint("ck_office_payment_method", "method IN ('Cash', 'Check')");
            table.HasCheckConstraint("ck_office_payment_invoice",
                "invoice_number IS NULL OR (length(btrim(invoice_number)) > 0 AND invoice_number !~ '[[:cntrl:]]')");
            table.HasCheckConstraint("ck_office_payment_date", "isfinite(posted_at) AND received_on = (posted_at AT TIME ZONE 'Asia/Manila')::date");
        });
        payments.HasKey(x => new { x.TenantId, x.Id });
        payments.Property(x => x.TenantId).HasColumnName("tenant_id");
        payments.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        payments.Property(x => x.UnitId).HasColumnName("unit_id");
        payments.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        payments.Property(x => x.Method).HasColumnName("method").HasMaxLength(8);
        payments.Property(x => x.InvoiceNumber).HasColumnName("invoice_number").HasMaxLength(80);
        payments.Property(x => x.ReceivedOn).HasColumnName("received_on");
        payments.Property(x => x.PostedBy).HasColumnName("posted_by");
        payments.Property(x => x.PostedAt).HasColumnName("posted_at");
        payments.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        payments.HasIndex(x => new { x.TenantId, x.UnitId, x.ReceivedOn });
        payments.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var reversals = model.Entity<OfficePaymentReversal>();
        reversals.ToTable("office_payment_reversals", table =>
        {
            table.HasCheckConstraint("ck_office_payment_reversal_amount", $"amount_centavos BETWEEN 1 AND {OfficePayment.MaxCentavos}");
            table.HasCheckConstraint("ck_office_payment_reversal_reason", "length(btrim(reason)) > 0 AND reason !~ '[[:cntrl:]]'");
            table.HasCheckConstraint("ck_office_payment_reversal_date",
                "isfinite(posted_at) AND effective_on = (posted_at AT TIME ZONE 'Asia/Manila')::date");
        });
        reversals.HasKey(x => new { x.TenantId, x.Id });
        reversals.Property(x => x.TenantId).HasColumnName("tenant_id");
        reversals.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        reversals.Property(x => x.UnitId).HasColumnName("unit_id");
        reversals.Property(x => x.PaymentId).HasColumnName("payment_id");
        reversals.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        reversals.Property(x => x.EffectiveOn).HasColumnName("effective_on");
        reversals.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(240);
        reversals.Property(x => x.PostedBy).HasColumnName("posted_by");
        reversals.Property(x => x.PostedAt).HasColumnName("posted_at");
        reversals.HasOne<OfficePayment>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.PaymentId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        reversals.HasIndex(x => new { x.TenantId, x.PaymentId }).IsUnique();
        reversals.HasIndex(x => new { x.TenantId, x.UnitId, x.EffectiveOn });
        reversals.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
