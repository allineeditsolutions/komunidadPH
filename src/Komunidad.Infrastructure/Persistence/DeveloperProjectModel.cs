using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class DeveloperProjectModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<DeveloperProject>();
        row.ToTable("developer_projects", table =>
        {
            table.HasCheckConstraint("ck_developer_project_size",
                "length(btrim(town)) BETWEEN 1 AND 120 AND planned_units BETWEEN 1 AND 1000000 AND phases BETWEEN 1 AND 1000 AND phases <= planned_units");
            table.HasCheckConstraint("ck_developer_project_lifecycle",
                "target_turnover BETWEEN DATE '1900-01-01' AND DATE '9998-12-31' AND revision >= 0 AND stage IN ('Selling', 'FirstMoveIns', 'AssociationOrganized', 'TurnoverPreparation', 'TurnedOver')");
            table.HasCheckConstraint("ck_developer_project_source", "source_association_id <> tenant_id");
        });
        row.HasKey(x => x.TenantId);
        row.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        row.Property(x => x.SourceAssociationId).HasColumnName("source_association_id");
        row.Property(x => x.ProvisionedBy).HasColumnName("provisioned_by");
        row.Property(x => x.Town).HasColumnName("town").HasMaxLength(120);
        row.Property(x => x.PlannedUnits).HasColumnName("planned_units");
        row.Property(x => x.Phases).HasColumnName("phases");
        row.Property(x => x.TargetTurnover).HasColumnName("target_turnover");
        row.Property(x => x.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(32);
        row.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        row.HasOne<Association>().WithOne().HasForeignKey<DeveloperProject>(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        row.HasOne<Association>().WithMany().HasForeignKey(x => x.SourceAssociationId).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var readiness = model.Entity<DeveloperReadinessItem>();
        readiness.ToTable("developer_readiness_items", table =>
        {
            table.HasCheckConstraint("ck_developer_readiness_requirement",
                "requirement IN ('ReconciledRecords', 'Registration', 'Bylaws', 'Election', 'Banking', 'OpenWork', 'CommonAreas', 'VendorContracts')");
            table.HasCheckConstraint("ck_developer_readiness_evidence",
                "revision > 0 AND (NOT completed OR evidence IS NOT NULL) AND (evidence IS NULL OR (length(btrim(evidence)) BETWEEN 1 AND 500 AND evidence !~ '[[:cntrl:]]'))");
        });
        readiness.HasKey(x => new { x.TenantId, x.Requirement });
        readiness.Property(x => x.TenantId).HasColumnName("tenant_id");
        readiness.Property(x => x.Requirement).HasColumnName("requirement").HasConversion<string>().HasMaxLength(32);
        readiness.Property(x => x.Completed).HasColumnName("completed");
        readiness.Property(x => x.Evidence).HasColumnName("evidence").HasMaxLength(500);
        readiness.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        readiness.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        readiness.HasOne<DeveloperProject>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        readiness.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var inventory = model.Entity<DeveloperInventoryUnit>();
        inventory.ToTable("developer_inventory_units", table => table.HasCheckConstraint("ck_developer_inventory_dates",
            "isfinite(starts_on) AND (sold_on IS NULL OR (isfinite(sold_on) AND sold_on >= starts_on))"));
        inventory.HasKey(x => new { x.TenantId, x.UnitId });
        inventory.Property(x => x.TenantId).HasColumnName("tenant_id");
        inventory.Property(x => x.UnitId).HasColumnName("unit_id");
        inventory.Property(x => x.StartsOn).HasColumnName("starts_on");
        inventory.Property(x => x.SoldOn).HasColumnName("sold_on");
        inventory.HasOne<DeveloperProject>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        inventory.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        inventory.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var allocation = model.Entity<DeveloperDuesAllocation>();
        allocation.ToTable("developer_dues_allocations", table => table.HasCheckConstraint("ck_developer_allocation_amount",
            $"amount_centavos BETWEEN 1 AND {OfficePayment.MaxCentavos}"));
        allocation.HasKey(x => new { x.TenantId, x.PaymentId, x.ChargeId });
        allocation.Property(x => x.TenantId).HasColumnName("tenant_id");
        allocation.Property(x => x.UnitId).HasColumnName("unit_id");
        allocation.Property(x => x.PaymentId).HasColumnName("payment_id");
        allocation.Property(x => x.ChargeId).HasColumnName("charge_id");
        allocation.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        allocation.HasOne<OfficePayment>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.PaymentId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        allocation.HasOne<DuesChargeEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId, x.ChargeId })
            .HasPrincipalKey(x => new { x.TenantId, x.UnitId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        allocation.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
