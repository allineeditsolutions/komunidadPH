using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class CertifiedMemberRosterModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<CertifiedMemberRoster>();
        row.ToTable("certified_member_rosters", table =>
        {
            table.HasCheckConstraint("ck_member_roster_reference", """
                as_of = (captured_at AT TIME ZONE 'Asia/Manila')::date AND row_count >= 0
                AND octet_length(reference_csv) BETWEEN 1 AND 5242880 AND reference_sha256 = encode(sha256(reference_csv), 'hex')
                """);
            table.HasCheckConstraint("ck_member_roster_certification", """
                (recorded_at IS NULL AND recorded_by IS NULL AND secretary IS NULL AND president IS NULL AND signed_pdf IS NULL AND certified_sha256 IS NULL)
                OR (recorded_at IS NOT NULL AND recorded_at >= captured_at AND recorded_by IS NOT NULL AND secretary IS NOT NULL AND president IS NOT NULL
                    AND length(btrim(secretary)) > 0 AND length(btrim(president)) > 0
                    AND signed_pdf IS NOT NULL AND octet_length(signed_pdf) BETWEEN 6 AND 5242880 AND certified_sha256 IS NOT NULL
                    AND certified_sha256 = encode(sha256(signed_pdf), 'hex'))
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.AsOf).HasColumnName("as_of");
        row.Property(x => x.RowCount).HasColumnName("row_count");
        row.Property(x => x.ReferenceCsv).HasColumnName("reference_csv");
        row.Property(x => x.ReferenceSha256).HasColumnName("reference_sha256").HasMaxLength(64);
        row.Property(x => x.CapturedBy).HasColumnName("captured_by");
        row.Property(x => x.CapturedAt).HasColumnName("captured_at");
        row.Property(x => x.SignedPdf).HasColumnName("signed_pdf");
        row.Property(x => x.CertifiedSha256).HasColumnName("certified_sha256").HasMaxLength(64);
        row.Property(x => x.Secretary).HasColumnName("secretary").HasMaxLength(120);
        row.Property(x => x.President).HasColumnName("president").HasMaxLength(120);
        row.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        row.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        row.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        row.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
