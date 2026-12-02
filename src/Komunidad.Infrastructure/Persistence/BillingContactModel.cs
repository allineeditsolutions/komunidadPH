using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class BillingContactModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var contacts = model.Entity<BillingContact>();
        contacts.ToTable("billing_contacts", table =>
            table.HasCheckConstraint("ck_billing_contact_challenge", """
                (pending_email IS NULL AND code_hash IS NULL AND expires_at IS NULL)
                OR (pending_email IS NOT NULL AND code_hash IS NOT NULL AND code_hash ~ '^[0-9a-f]{64}$' AND expires_at IS NOT NULL)
                """));
        contacts.HasKey(x => new { x.TenantId, x.UserId });
        contacts.Property(x => x.TenantId).HasColumnName("tenant_id");
        contacts.Property(x => x.UserId).HasColumnName("user_id");
        contacts.Property(x => x.VerifiedEmail).HasColumnName("verified_email");
        contacts.Property(x => x.PendingEmail).HasColumnName("pending_email");
        contacts.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(64);
        contacts.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        contacts.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        contacts.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var emails = model.Entity<DepositDecisionEmail>();
        emails.ToTable("deposit_decision_emails");
        emails.HasKey(x => new { x.TenantId, x.DepositId });
        emails.Property(x => x.TenantId).HasColumnName("tenant_id");
        emails.Property(x => x.DepositId).HasColumnName("deposit_id");
        emails.Property(x => x.RequestedBy).HasColumnName("requested_by");
        emails.Property(x => x.RequestedAt).HasColumnName("requested_at");
        emails.Property(x => x.Submitted).HasColumnName("submitted");
        emails.HasOne<BankDepositDecision>().WithOne().HasForeignKey<DepositDecisionEmail>(x => new { x.TenantId, x.DepositId })
            .OnDelete(DeleteBehavior.Restrict);
        emails.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var statementEmails = model.Entity<StatementEmailAttempt>();
        statementEmails.ToTable("statement_email_attempts");
        statementEmails.HasKey(x => new { x.TenantId, x.RunId, x.RecipientId });
        statementEmails.Property(x => x.TenantId).HasColumnName("tenant_id");
        statementEmails.Property(x => x.RunId).HasColumnName("run_id");
        statementEmails.Property(x => x.RecipientId).HasColumnName("recipient_id");
        statementEmails.Property(x => x.RequestedBy).HasColumnName("requested_by");
        statementEmails.Property(x => x.RequestedAt).HasColumnName("requested_at");
        statementEmails.Property(x => x.Submitted).HasColumnName("submitted");
        statementEmails.HasOne<BillingRun>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.RunId })
            .OnDelete(DeleteBehavior.Restrict);
        statementEmails.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var sms = model.Entity<StatementSmsAttempt>();
        sms.ToTable("statement_sms_attempts", table => table.HasCheckConstraint("ck_statement_sms_outcome",
            "outcome IS NULL OR outcome IN ('Submitted', 'Unconfirmed', 'Skipped')"));
        sms.HasKey(x => new { x.TenantId, x.RunId, x.RecipientId });
        sms.Property(x => x.TenantId).HasColumnName("tenant_id");
        sms.Property(x => x.RunId).HasColumnName("run_id");
        sms.Property(x => x.RecipientId).HasColumnName("recipient_id");
        sms.Property(x => x.RequestedBy).HasColumnName("requested_by");
        sms.Property(x => x.RequestedAt).HasColumnName("requested_at");
        sms.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(16);
        sms.HasOne<BillingRun>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.RunId }).OnDelete(DeleteBehavior.Restrict);
        sms.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
