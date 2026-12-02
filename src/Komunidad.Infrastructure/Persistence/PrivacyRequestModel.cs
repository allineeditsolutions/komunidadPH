using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class PrivacyRequestModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var consent = model.Entity<ResidentConsent>();
        consent.ToTable("resident_consents");
        consent.HasKey(x => new { x.TenantId, x.UserId });
        consent.Property(x => x.TenantId).HasColumnName("tenant_id");
        consent.Property(x => x.UserId).HasColumnName("user_id");
        consent.Property(x => x.CommunityUpdates).HasColumnName("community_updates");
        consent.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        consent.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var mobile = model.Entity<ResidentMobileContact>();
        mobile.ToTable("resident_mobile_contacts", table =>
        {
            table.HasCheckConstraint("ck_resident_mobile_sms_verified", "NOT statement_sms_enabled OR verified_number IS NOT NULL");
            table.HasCheckConstraint("ck_resident_mobile_challenge", """
                (pending_number IS NULL AND protected_code_hash IS NULL AND expires_at IS NULL AND failed_attempts = 0)
                OR (pending_number IS NOT NULL AND protected_code_hash IS NOT NULL AND expires_at IS NOT NULL AND expires_at > last_requested_at
                    AND failed_attempts BETWEEN 0 AND 4)
                """);
        });
        mobile.HasKey(x => new { x.TenantId, x.UserId });
        mobile.Property(x => x.TenantId).HasColumnName("tenant_id");
        mobile.Property(x => x.UserId).HasColumnName("user_id");
        mobile.Property(x => x.VerifiedNumber).HasColumnName("verified_number");
        mobile.Property(x => x.PendingNumber).HasColumnName("pending_number");
        mobile.Property(x => x.ProtectedCodeHash).HasColumnName("protected_code_hash");
        mobile.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        mobile.Property(x => x.LastRequestedAt).HasColumnName("last_requested_at");
        mobile.Property(x => x.FailedAttempts).HasColumnName("failed_attempts");
        mobile.Property(x => x.StatementSmsEnabled).HasColumnName("statement_sms_enabled").HasDefaultValue(false);
        mobile.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        mobile.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var row = model.Entity<PrivacyRequest>();
        row.ToTable("privacy_requests", table =>
        {
            table.HasCheckConstraint("ck_privacy_request_details", """
                kind IN ('Access', 'Correction', 'Export') AND length(protected_details) BETWEEN 1 AND 16384
                """);
            table.HasCheckConstraint("ck_privacy_request_closure", """
                (closed_by IS NULL AND closed_at IS NULL AND outcome IS NULL AND protected_response IS NULL)
                OR (closed_by IS NOT NULL AND closed_at IS NOT NULL AND closed_at >= requested_at
                    AND outcome IS NOT NULL AND outcome IN ('Resolved', 'Declined')
                    AND protected_response IS NOT NULL AND length(protected_response) BETWEEN 1 AND 16384)
                """);
            table.HasCheckConstraint("ck_privacy_request_export_approval", """
                NOT export_approved OR (kind = 'Export' AND closed_at IS NOT NULL AND outcome = 'Resolved')
                """);
        });
        row.HasKey(x => new { x.TenantId, x.Id });
        row.Property(x => x.TenantId).HasColumnName("tenant_id");
        row.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        row.Property(x => x.RequestedBy).HasColumnName("requested_by");
        row.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(16);
        row.Property(x => x.ProtectedDetails).HasColumnName("protected_details");
        row.Property(x => x.RequestedAt).HasColumnName("requested_at");
        row.Property(x => x.ClosedBy).HasColumnName("closed_by");
        row.Property(x => x.ClosedAt).HasColumnName("closed_at");
        row.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(16);
        row.Property(x => x.ProtectedResponse).HasColumnName("protected_response");
        row.Property(x => x.ExportApproved).HasColumnName("export_approved").HasDefaultValue(false);
        row.Property(x => x.NotifyByEmail).HasColumnName("notify_by_email").HasDefaultValue(false);
        row.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        row.HasIndex(x => new { x.TenantId, x.RequestedBy, x.Sequence });
        row.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var email = model.Entity<PrivacyRequestEmailAttempt>();
        email.ToTable("privacy_request_email_attempts");
        email.HasKey(x => new { x.TenantId, x.RequestId });
        email.Property(x => x.TenantId).HasColumnName("tenant_id");
        email.Property(x => x.RequestId).HasColumnName("request_id");
        email.Property(x => x.RequestedBy).HasColumnName("requested_by");
        email.Property(x => x.RequestedAt).HasColumnName("requested_at");
        email.Property(x => x.Submitted).HasColumnName("submitted");
        email.HasOne<PrivacyRequest>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.RequestId }).OnDelete(DeleteBehavior.Restrict);
        email.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
