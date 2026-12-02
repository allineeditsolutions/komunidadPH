using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class BillableSpaceModel
{
    public static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        const string codePattern = "^[A-Z0-9][A-Z0-9 ._-]{0,63}$";
        var units = model.Entity<Unit>();
        units.ToTable("units", table =>
        {
            table.HasCheckConstraint("ck_unit_dues_class", $"dues_class ~ '{codePattern}'");
            table.HasCheckConstraint("ck_unit_share_weight", "share_weight > 0");
        });
        units.Property(x => x.DuesClass).HasColumnName("dues_class").HasMaxLength(64);
        units.Property(x => x.ShareWeight).HasColumnName("share_weight").HasPrecision(14, 4);

        var spaces = model.Entity<BillableSpace>();
        spaces.ToTable("billable_spaces", table =>
        {
            table.HasCheckConstraint("ck_billable_space_code", $"code ~ '{codePattern}'");
            table.HasCheckConstraint("ck_billable_space_kind", "kind IN ('Parking', 'Storage', 'Other')");
            table.HasCheckConstraint("ck_billable_space_area", "area_sqm > 0");
            table.HasCheckConstraint("ck_billable_space_rate_class", $"rate_class ~ '{codePattern}'");
        });
        spaces.HasKey(x => new { x.TenantId, x.Id });
        spaces.Property(x => x.TenantId).HasColumnName("tenant_id");
        spaces.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        spaces.Property(x => x.UnitId).HasColumnName("unit_id");
        spaces.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        spaces.Property(x => x.Code).HasColumnName("code").HasMaxLength(64);
        spaces.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(16);
        spaces.Property(x => x.AreaSqm).HasColumnName("area_sqm").HasPrecision(12, 2);
        spaces.Property(x => x.RateClass).HasColumnName("rate_class").HasMaxLength(64);
        spaces.Property(x => x.Active).HasColumnName("active");
        spaces.HasIndex(x => new { x.TenantId, x.UnitId, x.Code }).IsUnique();
        spaces.HasIndex(x => new { x.TenantId, x.UnitId, x.Sequence }).IsUnique();
        spaces.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        spaces.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
