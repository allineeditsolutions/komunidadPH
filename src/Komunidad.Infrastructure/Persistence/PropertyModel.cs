using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class PropertyModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var nodes = model.Entity<PropertyNode>();
        nodes.ToTable("property_nodes", table =>
        {
            table.HasCheckConstraint("ck_property_node_kind", "kind IN ('Phase','Block','Building','Tower','Floor')");
            table.HasCheckConstraint("ck_property_node_code", "code ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
        });
        nodes.HasKey(x => new { x.TenantId, x.Id });
        nodes.Property(x => x.TenantId).HasColumnName("tenant_id");
        nodes.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        nodes.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        nodes.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(16);
        nodes.Property(x => x.Code).HasColumnName("code").HasMaxLength(64);
        nodes.Property(x => x.ParentId).HasColumnName("parent_id");
        nodes.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        nodes.HasIndex(x => new { x.TenantId, x.ParentId, x.Kind, x.Code }).IsUnique().HasFilter("parent_id IS NOT NULL");
        nodes.HasIndex(x => new { x.TenantId, x.Kind, x.Code }).IsUnique().HasFilter("parent_id IS NULL");
        nodes.HasOne<PropertyNode>().WithMany().HasForeignKey(x => new { x.TenantId, x.ParentId }).OnDelete(DeleteBehavior.Restrict);
        nodes.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        nodes.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var people = model.Entity<PropertyPerson>();
        people.ToTable("property_people", table =>
        {
            table.HasCheckConstraint("ck_property_person_kind", "kind IN ('Individual','Corporate')");
            table.HasCheckConstraint("ck_property_person_name", "length(btrim(name)) > 0");
        });
        people.HasKey(x => new { x.TenantId, x.Id });
        people.Property(x => x.TenantId).HasColumnName("tenant_id");
        people.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        people.Property(x => x.Name).HasColumnName("name").HasMaxLength(160);
        people.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(16);
        people.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        people.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var occupancy = model.Entity<UnitOccupancy>();
        occupancy.ToTable("unit_occupancies", table =>
        {
            table.HasCheckConstraint("ck_unit_occupancy_relation", "relation IN ('Owner','CoOwner','Tenant','Household')");
            table.HasCheckConstraint("ck_unit_occupancy_dates", """
                isfinite(starts_on) AND ((ends_on IS NULL AND relation <> 'Tenant') OR
                    (ends_on IS NOT NULL AND isfinite(ends_on) AND ends_on > starts_on))
                """);
        });
        occupancy.HasKey(x => new { x.TenantId, x.Id });
        occupancy.HasAlternateKey(x => new { x.TenantId, x.UnitId, x.Id });
        occupancy.Property(x => x.TenantId).HasColumnName("tenant_id");
        occupancy.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        occupancy.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        occupancy.Property(x => x.UnitId).HasColumnName("unit_id");
        occupancy.Property(x => x.PersonId).HasColumnName("person_id");
        occupancy.Property(x => x.ResidentGrantId).HasColumnName("resident_grant_id");
        occupancy.Property(x => x.Relation).HasColumnName("relation").HasConversion<string>().HasMaxLength(16);
        occupancy.Property(x => x.StartsOn).HasColumnName("starts_on");
        occupancy.Property(x => x.EndsOn).HasColumnName("ends_on");
        occupancy.HasIndex(x => new { x.TenantId, x.UnitId, x.Sequence }).IsUnique();
        occupancy.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        occupancy.HasOne<PropertyPerson>().WithMany().HasForeignKey(x => new { x.TenantId, x.PersonId }).OnDelete(DeleteBehavior.Restrict);
        occupancy.HasOne<UnitGrant>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.ResidentGrantId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        occupancy.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var units = model.Entity<Unit>();
        units.Property(x => x.PropertyNodeId).HasColumnName("property_node_id");
        units.Property(x => x.AreaSqm).HasColumnName("area_sqm").HasPrecision(12, 2);
        units.Property(x => x.BillToOccupancyId).HasColumnName("bill_to_occupancy_id");
        units.HasOne<PropertyNode>().WithMany().HasForeignKey(x => new { x.TenantId, x.PropertyNodeId })
            .OnDelete(DeleteBehavior.Restrict);
        units.HasOne<UnitOccupancy>().WithMany()
            .HasForeignKey(x => new { x.TenantId, UnitId = x.Id, x.BillToOccupancyId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var imports = model.Entity<PropertyImport>();
        imports.ToTable("property_imports", table =>
        {
            table.HasCheckConstraint("ck_property_import_hash", "source_hash ~ '^[0-9a-f]{64}$'");
            table.HasCheckConstraint("ck_property_import_counts",
                "unit_count BETWEEN 0 AND 1000 AND occupancy_count BETWEEN 0 AND 1000 AND unit_count + occupancy_count > 0");
        });
        imports.HasKey(x => new { x.TenantId, x.Id });
        imports.Property(x => x.TenantId).HasColumnName("tenant_id");
        imports.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        imports.Property(x => x.SourceHash).HasColumnName("source_hash").HasMaxLength(64);
        imports.Property(x => x.UnitCount).HasColumnName("unit_count");
        imports.Property(x => x.OccupancyCount).HasColumnName("occupancy_count");
        imports.Property(x => x.ImportedBy).HasColumnName("imported_by");
        imports.Property(x => x.ImportedAt).HasColumnName("imported_at");
        imports.HasIndex(x => new { x.TenantId, x.SourceHash }).IsUnique();
        imports.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        imports.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
