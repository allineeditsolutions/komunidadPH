using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class VendorModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<ServiceVendor>();
        row.ToTable("service_vendors", table =>
        {
            table.HasCheckConstraint("ck_vendor_profile", """
                length(btrim(name)) BETWEEN 1 AND 160 AND length(btrim(service)) BETWEEN 1 AND 120
                AND (rating IS NULL OR rating BETWEEN 1 AND 5) AND revision >= 0
                """);
            table.HasCheckConstraint("ck_vendor_documents", """
                jsonb_typeof(documents) = 'array' AND jsonb_array_length(documents) BETWEEN 1 AND 12
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.Name).HasColumnName("name").HasMaxLength(160);
        row.Property(x => x.Service).HasColumnName("service").HasMaxLength(120);
        row.Property(x => x.Rating).HasColumnName("rating").HasPrecision(2, 1);
        row.Property(x => x.Active).HasColumnName("active");
        row.Property(x => x.Documents).HasColumnName("documents").HasColumnType("jsonb");
        row.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        row.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        row.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
