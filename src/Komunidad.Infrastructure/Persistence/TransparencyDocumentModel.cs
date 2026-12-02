using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class TransparencyDocumentModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var document = model.Entity<TransparencyDocument>();
        document.ToTable("transparency_documents", table =>
        {
            table.HasCheckConstraint("ck_transparency_document_details", """
                length(btrim(title)) > 0 AND category IN ('FinancialStatement', 'Budget', 'Bylaws', 'Other')
                AND octet_length(pdf) BETWEEN 12 AND 5242880 AND sha256 ~ '^[a-f0-9]{64}$'
                """);
            table.HasCheckConstraint("ck_transparency_document_withdrawal", """
                (withdrawn_at IS NULL AND withdrawn_by IS NULL) OR
                (withdrawn_at IS NOT NULL AND withdrawn_by IS NOT NULL AND withdrawn_at >= published_at)
                """);
        });
        document.HasKey(x => new { x.TenantId, x.Id });
        document.Property(x => x.TenantId).HasColumnName("tenant_id");
        document.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        document.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        document.Property(x => x.Title).HasColumnName("title").HasMaxLength(160);
        document.Property(x => x.Category).HasColumnName("category").HasMaxLength(20);
        document.Property(x => x.Pdf).HasColumnName("pdf");
        document.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        document.Property(x => x.PublishedBy).HasColumnName("published_by");
        document.Property(x => x.PublishedAt).HasColumnName("published_at");
        document.Property(x => x.WithdrawnBy).HasColumnName("withdrawn_by");
        document.Property(x => x.WithdrawnAt).HasColumnName("withdrawn_at");
        document.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        document.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        document.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
