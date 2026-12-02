using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class DeveloperHandoverReviewModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<DeveloperHandoverReview>();
        row.ToTable("developer_handover_reviews", table =>
        {
            table.HasCheckConstraint("ck_developer_handover_review_archive",
                $"octet_length(archive) BETWEEN 22 AND {DeveloperHandoverReview.MaxArchiveBytes} AND archive_sha256 = encode(sha256(archive), 'hex')");
            table.HasCheckConstraint("ck_developer_handover_review_snapshot",
                "isfinite(snapshot_at) AND isfinite(prepared_at) AND snapshot_at <= prepared_at AND readiness BETWEEN 0 AND 100 AND open_items BETWEEN 0 AND 9");
            table.HasCheckConstraint("ck_developer_handover_certification", """
                (certified_by IS NULL AND certified_at IS NULL AND president_id IS NULL AND treasurer_id IS NULL AND
                    board_resolution IS NULL AND approved_on IS NULL AND president_signed_at IS NULL AND treasurer_signed_at IS NULL)
                OR (certified_by IS NOT NULL AND certified_at >= prepared_at AND certified_at IS NOT NULL AND
                    president_id IS NOT NULL AND treasurer_id IS NOT NULL AND president_id <> treasurer_id AND
                    board_resolution IS NOT NULL AND length(btrim(board_resolution)) > 0 AND board_resolution !~ '[[:cntrl:]]' AND
                    approved_on IS NOT NULL AND approved_on BETWEEN DATE '1900-01-01' AND DATE '9998-12-31' AND readiness = 100 AND open_items = 0)
                """);
            table.HasCheckConstraint("ck_developer_handover_signatures", """
                (president_signed_at IS NULL OR president_signed_at >= certified_at) AND
                (treasurer_signed_at IS NULL OR treasurer_signed_at >= certified_at) AND
                (cutoff_at IS NOT NULL) = (president_signed_at IS NOT NULL AND treasurer_signed_at IS NOT NULL) AND
                (cutoff_at IS NULL OR cutoff_at = greatest(president_signed_at, treasurer_signed_at,
                    approved_on::timestamp AT TIME ZONE 'Asia/Manila'))
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.PreparedBy).HasColumnName("prepared_by");
        row.Property(x => x.PreparedAt).HasColumnName("prepared_at");
        row.Property(x => x.SnapshotAt).HasColumnName("snapshot_at");
        row.Property(x => x.Readiness).HasColumnName("readiness");
        row.Property(x => x.OpenItems).HasColumnName("open_items");
        row.Property(x => x.ArchiveSha256).HasColumnName("archive_sha256").HasMaxLength(64);
        row.Property(x => x.Archive).HasColumnName("archive");
        row.Property(x => x.CertifiedBy).HasColumnName("certified_by");
        row.Property(x => x.CertifiedAt).HasColumnName("certified_at");
        row.Property(x => x.PresidentId).HasColumnName("president_id");
        row.Property(x => x.TreasurerId).HasColumnName("treasurer_id");
        row.Property(x => x.BoardResolution).HasColumnName("board_resolution").HasMaxLength(200);
        row.Property(x => x.ApprovedOn).HasColumnName("approved_on");
        row.Property(x => x.PresidentSignedAt).HasColumnName("president_signed_at");
        row.Property(x => x.TreasurerSignedAt).HasColumnName("treasurer_signed_at");
        row.Property(x => x.CutoffAt).HasColumnName("cutoff_at");
        row.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        row.HasIndex(x => x.TenantId, "IX_developer_handover_final").IsUnique().HasFilter("cutoff_at IS NOT NULL");
        row.HasOne<DeveloperProject>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
