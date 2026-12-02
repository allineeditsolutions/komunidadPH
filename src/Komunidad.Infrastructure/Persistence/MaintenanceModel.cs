using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class MaintenanceModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<MaintenanceRequest>();
        row.ToTable("maintenance_requests", table =>
        {
            table.HasCheckConstraint("ck_maintenance_category", "category IN ('Streetlights', 'Drainage', 'Roads', 'Grounds', 'Security')");
            table.HasCheckConstraint("ck_maintenance_text", """
                length(protected_title) BETWEEN 1 AND 2048
                AND (protected_details IS NULL OR length(protected_details) BETWEEN 1 AND 16384)
                """);
            table.HasCheckConstraint("ck_maintenance_photo", $$"""
                (protected_photo IS NULL AND photo_type IS NULL AND photo_sha256 IS NULL) OR
                (protected_photo IS NOT NULL AND octet_length(protected_photo) BETWEEN 1 AND {{MaintenanceRequest.MaxPhotoBytes + 1024}}
                    AND photo_type IS NOT NULL AND photo_type IN ('image/jpeg', 'image/png')
                    AND photo_sha256 IS NOT NULL AND photo_sha256 ~ '^[a-f0-9]{64}$')
                """);
            table.HasCheckConstraint("ck_maintenance_status", """
                status IN ('New', 'InProgress', 'Resolved') AND
                ((revision = 0 AND updated_at IS NULL AND status = 'New' AND assignee_id IS NULL AND vendor_id IS NULL)
                    OR (revision > 0 AND updated_at IS NOT NULL AND updated_at >= requested_at))
                """);
            table.HasCheckConstraint("ck_maintenance_assignment", """
                (vendor_id IS NULL AND assigned_vendor_name IS NULL)
                OR (vendor_id IS NOT NULL AND assignee_id IS NULL AND assigned_vendor_name IS NOT NULL
                    AND length(btrim(assigned_vendor_name)) > 0)
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.UnitId).HasColumnName("unit_id");
        row.Property(x => x.RequestedBy).HasColumnName("requested_by");
        row.Property(x => x.RequestedAt).HasColumnName("requested_at");
        row.Property(x => x.Category).HasColumnName("category").HasMaxLength(20);
        row.Property(x => x.ProtectedTitle).HasColumnName("protected_title");
        row.Property(x => x.ProtectedDetails).HasColumnName("protected_details");
        row.Property(x => x.ProtectedPhoto).HasColumnName("protected_photo");
        row.Property(x => x.PhotoType).HasColumnName("photo_type").HasMaxLength(10);
        row.Property(x => x.PhotoSha256).HasColumnName("photo_sha256").HasMaxLength(64);
        row.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(12);
        row.Property(x => x.AssigneeId).HasColumnName("assignee_id");
        row.Property(x => x.VendorId).HasColumnName("vendor_id");
        row.Property(x => x.AssignedVendorName).HasColumnName("assigned_vendor_name").HasMaxLength(160);
        row.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        row.Property(x => x.Revision).HasColumnName("revision");
        row.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        row.HasIndex(x => new { x.TenantId, x.RequestedBy, x.Sequence });
        row.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        row.HasOne<ServiceVendor>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.VendorId }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
