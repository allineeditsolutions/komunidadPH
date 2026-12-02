using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class AnnouncementModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var row = model.Entity<Announcement>();
        row.ToTable("announcements", table =>
        {
            table.HasCheckConstraint("ck_announcement_text", "length(btrim(title)) > 0 AND length(btrim(body)) > 0");
            table.HasCheckConstraint("ck_announcement_withdrawal", """
                (withdrawn_at IS NULL AND withdrawn_by IS NULL) OR
                (withdrawn_at IS NOT NULL AND withdrawn_by IS NOT NULL AND withdrawn_at >= published_at)
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.Title).HasColumnName("title").HasMaxLength(120);
        row.Property(x => x.Body).HasColumnName("body").HasMaxLength(4000);
        row.Property(x => x.Emergency).HasColumnName("emergency");
        row.Property(x => x.PublishedBy).HasColumnName("published_by");
        row.Property(x => x.PublishedAt).HasColumnName("published_at");
        row.Property(x => x.WithdrawnBy).HasColumnName("withdrawn_by");
        row.Property(x => x.WithdrawnAt).HasColumnName("withdrawn_at");
        row.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        row.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var email = model.Entity<AnnouncementEmailAttempt>();
        email.ToTable("announcement_email_attempts");
        email.HasKey(x => new { x.TenantId, x.AnnouncementId, x.RecipientId });
        email.Property(x => x.TenantId).HasColumnName("tenant_id");
        email.Property(x => x.AnnouncementId).HasColumnName("announcement_id");
        email.Property(x => x.RecipientId).HasColumnName("recipient_id");
        email.Property(x => x.RequestedBy).HasColumnName("requested_by");
        email.Property(x => x.RequestedAt).HasColumnName("requested_at");
        email.Property(x => x.Submitted).HasColumnName("submitted");
        email.HasOne<Announcement>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.AnnouncementId })
            .OnDelete(DeleteBehavior.Restrict);
        email.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var sms = model.Entity<AnnouncementSmsAttempt>();
        sms.ToTable("announcement_sms_attempts", table => table.HasCheckConstraint("ck_announcement_sms_outcome",
            "outcome IS NULL OR outcome IN ('Submitted', 'Unconfirmed', 'Skipped')"));
        sms.HasKey(x => new { x.TenantId, x.AnnouncementId, x.RecipientId });
        sms.Property(x => x.TenantId).HasColumnName("tenant_id");
        sms.Property(x => x.AnnouncementId).HasColumnName("announcement_id");
        sms.Property(x => x.RecipientId).HasColumnName("recipient_id");
        sms.Property(x => x.RequestedBy).HasColumnName("requested_by");
        sms.Property(x => x.RequestedAt).HasColumnName("requested_at");
        sms.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(16);
        sms.HasOne<Announcement>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.AnnouncementId })
            .OnDelete(DeleteBehavior.Restrict);
        sms.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
