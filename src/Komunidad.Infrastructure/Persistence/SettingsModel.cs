using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class SettingsModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var versions = model.Entity<SettingVersion>();
        versions.ToTable("setting_versions", table =>
        {
            table.HasCheckConstraint("ck_setting_version_layer", "layer IN (2, 3)");
            table.HasCheckConstraint("ck_setting_version_reason", "reason IN ('routine_update', 'board_decision', 'policy_change', 'correction')");
            table.HasCheckConstraint("ck_setting_version_time", "requested_effective_at IS NULL OR requested_effective_at >= proposed_at");
            table.HasCheckConstraint("ck_setting_version_catalog", """
                (key = 'association.unit_label' AND layer = 2 AND value IN ('"Lot"'::jsonb, '"Unit"'::jsonb)) OR
                (key = 'transparency.tenants_enabled' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR
                (key = 'gate.retention_days' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '3650'::jsonb) OR
                (key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR
                (key = 'expenses.treasurer_limit_pesos' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100000000'::jsonb) OR
                (key = 'billing.monthly_penalty_percent' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100'::jsonb) OR
                (key = 'billing.scheduled_day' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '28'::jsonb) OR
                (key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR
                (key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean') OR
                (layer = 3 AND jsonb_typeof(value) = 'boolean' AND key IN (
                    'role_permissions.board_member.audit.read', 'role_permissions.treasurer.audit.read',
                    'role_permissions.owner.unit.read', 'role_permissions.resident.unit.read',
                    'role_permissions.authorized_representative.unit.read'))
                """);
        });
        versions.HasKey(x => new { x.TenantId, x.Id });
        versions.Property(x => x.TenantId).HasColumnName("tenant_id");
        versions.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        versions.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        versions.Property(x => x.Key).HasColumnName("key").HasMaxLength(80);
        versions.Property(x => x.Layer).HasColumnName("layer");
        versions.Property(x => x.Value).HasColumnName("value").HasColumnType("jsonb");
        versions.Property(x => x.ProposedBy).HasColumnName("proposed_by");
        versions.Property(x => x.ProposedAt).HasColumnName("proposed_at");
        versions.Property(x => x.RequestedEffectiveAt).HasColumnName("requested_effective_at");
        versions.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(40);
        versions.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        versions.HasIndex(x => new { x.TenantId, x.Key, x.Sequence });
        versions.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        versions.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var decisions = model.Entity<SettingDecision>();
        decisions.ToTable("setting_decisions");
        decisions.HasKey(x => new { x.TenantId, x.VersionId });
        decisions.Property(x => x.TenantId).HasColumnName("tenant_id");
        decisions.Property(x => x.VersionId).HasColumnName("version_id");
        decisions.Property(x => x.DecidedBy).HasColumnName("decided_by");
        decisions.Property(x => x.DecidedAt).HasColumnName("decided_at");
        decisions.Property(x => x.Approved).HasColumnName("approved");
        decisions.HasOne<SettingVersion>().WithOne().HasForeignKey<SettingDecision>(x => new { x.TenantId, Id = x.VersionId })
            .OnDelete(DeleteBehavior.Restrict);
        decisions.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var resolutions = model.Entity<SettingResolution>();
        resolutions.ToTable("setting_resolutions", table =>
        {
            table.HasCheckConstraint("ck_setting_resolution_content",
                $"octet_length(content) BETWEEN 6 AND {SettingResolution.MaxBytes} AND " +
                "substring(content FROM 1 FOR 5) = decode('255044462d', 'hex')");
            table.HasCheckConstraint("ck_setting_resolution_hash", "sha256 = encode(sha256(content), 'hex')");
        });
        resolutions.HasKey(x => new { x.TenantId, x.VersionId });
        resolutions.Property(x => x.TenantId).HasColumnName("tenant_id");
        resolutions.Property(x => x.VersionId).HasColumnName("version_id");
        resolutions.Property(x => x.Content).HasColumnName("content").HasColumnType("bytea");
        resolutions.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        resolutions.HasOne<SettingDecision>().WithOne().HasForeignKey<SettingResolution>(x => new { x.TenantId, x.VersionId })
            .OnDelete(DeleteBehavior.Restrict);
        resolutions.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var snapshots = model.Entity<SettingSnapshot>();
        snapshots.ToTable("setting_snapshots");
        snapshots.HasKey(x => new { x.TenantId, x.Id });
        snapshots.Property(x => x.TenantId).HasColumnName("tenant_id");
        snapshots.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        snapshots.Property(x => x.CapturedAt).HasColumnName("captured_at");
        snapshots.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        snapshots.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        snapshots.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
