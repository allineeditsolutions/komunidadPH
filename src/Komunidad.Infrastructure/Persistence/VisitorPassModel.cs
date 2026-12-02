using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class VisitorPassModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<VisitorPass>();
        row.ToTable("visitor_passes", table =>
        {
            table.HasCheckConstraint("ck_visitor_pass_window", """
                visit_on = (starts_at AT TIME ZONE 'Asia/Manila')::date
                AND visit_on = ((ends_at - interval '1 microsecond') AT TIME ZONE 'Asia/Manila')::date
                AND starts_at < ends_at AND created_at < ends_at
                AND (revoked_at IS NULL OR revoked_at >= created_at)
                """);
            table.HasCheckConstraint("ck_visitor_pass_credentials", """
                token_hash ~ '^[0-9a-f]{64}$' AND code_hash ~ '^[0-9a-f]{64}$'
                AND length(visitor_name_protected) BETWEEN 1 AND 4096 AND length(code_protected) BETWEEN 1 AND 1024
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.UnitId).HasColumnName("unit_id");
        row.Property(x => x.HostId).HasColumnName("host_id");
        row.Property(x => x.VisitorNameProtected).HasColumnName("visitor_name_protected");
        row.Property(x => x.CodeProtected).HasColumnName("code_protected");
        row.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(64);
        row.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
        row.Property(x => x.VisitOn).HasColumnName("visit_on");
        row.Property(x => x.StartsAt).HasColumnName("starts_at");
        row.Property(x => x.EndsAt).HasColumnName("ends_at");
        row.Property(x => x.CreatedAt).HasColumnName("created_at");
        row.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        row.HasIndex(x => new { x.TenantId, x.VisitOn, x.CodeHash }).IsUnique().HasDatabaseName("ux_visitor_pass_code_per_day");
        row.HasIndex(x => new { x.TenantId, x.TokenHash }).IsUnique();
        row.HasIndex(x => new { x.TenantId, x.HostId, x.Sequence }).IsUnique();
        row.HasIndex(x => new { x.TenantId, x.EndsAt });
        row.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var key = model.Entity<VisitorCodeKey>();
        key.ToTable("visitor_code_keys");
        key.HasKey(x => x.TenantId);
        key.Property(x => x.TenantId).HasColumnName("tenant_id");
        key.Property(x => x.ProtectedKey).HasColumnName("protected_key").HasMaxLength(1024);
        key.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        key.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var entry = model.Entity<GateEntry>();
        entry.ToTable("gate_entries");
        entry.HasKey(x => new { x.TenantId, x.PassId });
        entry.Property(x => x.TenantId).HasColumnName("tenant_id");
        entry.Property(x => x.PassId).HasColumnName("pass_id");
        entry.Property(x => x.OperationId).HasColumnName("operation_id");
        entry.Property(x => x.GuardId).HasColumnName("guard_id");
        entry.Property(x => x.EnteredAt).HasColumnName("entered_at");
        entry.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        entry.HasIndex(x => new { x.TenantId, x.OperationId }).IsUnique();
        entry.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        entry.HasIndex(x => new { x.TenantId, x.EnteredAt });
        entry.HasOne<VisitorPass>().WithOne().HasForeignKey<GateEntry>(x => new { x.TenantId, Id = x.PassId }).OnDelete(DeleteBehavior.Restrict);
        entry.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var exit = model.Entity<GateExit>();
        exit.ToTable("gate_exits");
        exit.HasKey(x => new { x.TenantId, x.PassId });
        exit.Property(x => x.TenantId).HasColumnName("tenant_id");
        exit.Property(x => x.PassId).HasColumnName("pass_id");
        exit.Property(x => x.OperationId).HasColumnName("operation_id");
        exit.Property(x => x.GuardId).HasColumnName("guard_id");
        exit.Property(x => x.ExitedAt).HasColumnName("exited_at");
        exit.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        exit.HasIndex(x => new { x.TenantId, x.OperationId }).IsUnique();
        exit.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        exit.HasIndex(x => new { x.TenantId, x.ExitedAt });
        exit.HasOne<GateEntry>().WithOne().HasForeignKey<GateExit>(x => new { x.TenantId, x.PassId }).OnDelete(DeleteBehavior.Restrict);
        exit.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
