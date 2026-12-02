using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class ComplianceModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var deadline = model.Entity<ComplianceDeadline>();
        deadline.ToTable("compliance_deadlines", table => table.HasCheckConstraint("ck_compliance_deadline_details", """
            length(btrim(title)) > 0 AND length(btrim(responsible)) > 0
            AND source IN ('Regulatory', 'Bylaws', 'Contract', 'Vendor', 'Internal')
            AND due_on BETWEEN '1900-01-01' AND '2100-12-31' AND reminder_days BETWEEN 0 AND 90
            AND revision >= 1 AND (completed_at IS NULL OR completed_at <= updated_at)
            AND (reminder_role IS NULL OR reminder_role IN ('AssociationAdmin', 'BoardMember', 'PropertyManager', 'Treasurer'))
            """));
        deadline.HasKey(x => new { x.TenantId, x.Id });
        deadline.Property(x => x.TenantId).HasColumnName("tenant_id");
        deadline.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        deadline.Property(x => x.Title).HasColumnName("title").HasMaxLength(160);
        deadline.Property(x => x.Source).HasColumnName("source").HasMaxLength(16);
        deadline.Property(x => x.Responsible).HasColumnName("responsible").HasMaxLength(100);
        deadline.Property(x => x.DueOn).HasColumnName("due_on");
        deadline.Property(x => x.ReminderDays).HasColumnName("reminder_days");
        deadline.Property(x => x.ReminderRole).HasColumnName("reminder_role").HasConversion<string>().HasMaxLength(24);
        deadline.Property(x => x.CompletedAt).HasColumnName("completed_at");
        deadline.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        deadline.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        deadline.HasIndex(x => new { x.TenantId, x.DueOn, x.Id });
        deadline.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        deadline.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var attempt = model.Entity<ComplianceReminderAttempt>();
        attempt.ToTable("compliance_reminder_attempts");
        attempt.HasKey(x => new { x.TenantId, x.DeadlineId, x.DueOn, x.RecipientId });
        attempt.Property(x => x.TenantId).HasColumnName("tenant_id");
        attempt.Property(x => x.DeadlineId).HasColumnName("deadline_id");
        attempt.Property(x => x.DueOn).HasColumnName("due_on");
        attempt.Property(x => x.RecipientId).HasColumnName("recipient_id");
        attempt.Property(x => x.ClaimedAt).HasColumnName("claimed_at");
        attempt.Property(x => x.Submitted).HasColumnName("submitted");
        attempt.HasOne<ComplianceDeadline>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.DeadlineId })
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
