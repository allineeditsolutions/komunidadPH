using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Audit;
using Komunidad.Application.Audit;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

public sealed class KomunidadDbContext(
    DbContextOptions<KomunidadDbContext> options, TenantScope scope, AuditContext? auditContext = null) : DbContext(options)
{
    public Guid? CurrentTenantId => scope.TenantId;
    public DbSet<Association> Associations => Set<Association>();
    public DbSet<DeveloperProject> DeveloperProjects => Set<DeveloperProject>();
    public DbSet<DeveloperInventoryUnit> DeveloperInventoryUnits => Set<DeveloperInventoryUnit>();
    public DbSet<DeveloperDuesAllocation> DeveloperDuesAllocations => Set<DeveloperDuesAllocation>();
    public DbSet<DeveloperReadinessItem> DeveloperReadinessItems => Set<DeveloperReadinessItem>();
    public DbSet<DeveloperHandoverReview> DeveloperHandoverReviews => Set<DeveloperHandoverReview>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<OfficerTurnover> OfficerTurnovers => Set<OfficerTurnover>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<UnitGrant> UnitGrants => Set<UnitGrant>();
    public DbSet<PropertyNode> PropertyNodes => Set<PropertyNode>();
    public DbSet<PropertyPerson> PropertyPeople => Set<PropertyPerson>();
    public DbSet<UnitOccupancy> UnitOccupancies => Set<UnitOccupancy>();
    public DbSet<PropertyImport> PropertyImports => Set<PropertyImport>();
    public DbSet<BillableSpace> BillableSpaces => Set<BillableSpace>();
    public DbSet<BillingRate> BillingRates => Set<BillingRate>();
    public DbSet<BillingRateResolution> BillingRateResolutions => Set<BillingRateResolution>();
    public DbSet<BillingRun> BillingRuns => Set<BillingRun>();
    public DbSet<StatementDelivery> StatementDeliveries => Set<StatementDelivery>();
    public DbSet<StatementEmailAttempt> StatementEmailAttempts => Set<StatementEmailAttempt>();
    public DbSet<StatementSmsAttempt> StatementSmsAttempts => Set<StatementSmsAttempt>();
    public DbSet<DuesChargeEntry> DuesChargeEntries => Set<DuesChargeEntry>();
    public DbSet<PenaltyRun> PenaltyRuns => Set<PenaltyRun>();
    public DbSet<PenaltyEntry> PenaltyEntries => Set<PenaltyEntry>();
    public DbSet<PenaltyCredit> PenaltyCredits => Set<PenaltyCredit>();
    public DbSet<AssociationExpense> AssociationExpenses => Set<AssociationExpense>();
    public DbSet<AnnualBudget> AnnualBudgets => Set<AnnualBudget>();
    public DbSet<AnnualReconciliation> AnnualReconciliations => Set<AnnualReconciliation>();
    public DbSet<AnnualStatementPackage> AnnualStatementPackages => Set<AnnualStatementPackage>();
    public DbSet<CertifiedMemberRoster> CertifiedMemberRosters => Set<CertifiedMemberRoster>();
    public DbSet<ComplianceDeadline> ComplianceDeadlines => Set<ComplianceDeadline>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<AnnouncementEmailAttempt> AnnouncementEmailAttempts => Set<AnnouncementEmailAttempt>();
    public DbSet<AnnouncementSmsAttempt> AnnouncementSmsAttempts => Set<AnnouncementSmsAttempt>();
    public DbSet<PrivacyRequest> PrivacyRequests => Set<PrivacyRequest>();
    public DbSet<ResidentConsent> ResidentConsents => Set<ResidentConsent>();
    public DbSet<ResidentMobileContact> ResidentMobileContacts => Set<ResidentMobileContact>();
    public DbSet<SandboxCheckout> SandboxCheckouts => Set<SandboxCheckout>();
    public DbSet<PrivacyRequestEmailAttempt> PrivacyRequestEmailAttempts => Set<PrivacyRequestEmailAttempt>();
    public DbSet<VisitorPass> VisitorPasses => Set<VisitorPass>();
    public DbSet<MaintenanceRequest> MaintenanceRequests => Set<MaintenanceRequest>();
    public DbSet<ServiceVendor> ServiceVendors => Set<ServiceVendor>();
    public DbSet<GateEntry> GateEntries => Set<GateEntry>();
    public DbSet<GateExit> GateExits => Set<GateExit>();
    public DbSet<VisitorCodeKey> VisitorCodeKeys => Set<VisitorCodeKey>();
    public DbSet<ComplianceReminderAttempt> ComplianceReminderAttempts => Set<ComplianceReminderAttempt>();
    public DbSet<TransparencyDocument> TransparencyDocuments => Set<TransparencyDocument>();
    public DbSet<DuesReversal> DuesReversals => Set<DuesReversal>();
    public DbSet<ChargeDispute> ChargeDisputes => Set<ChargeDispute>();
    public DbSet<PaymentPlan> PaymentPlans => Set<PaymentPlan>();
    public DbSet<OfficePayment> OfficePayments => Set<OfficePayment>();
    public DbSet<OfficePaymentReversal> OfficePaymentReversals => Set<OfficePaymentReversal>();
    public DbSet<BankDeposit> BankDeposits => Set<BankDeposit>();
    public DbSet<BankDepositDecision> BankDepositDecisions => Set<BankDepositDecision>();
    public DbSet<BillingContact> BillingContacts => Set<BillingContact>();
    public DbSet<DepositDecisionEmail> DepositDecisionEmails => Set<DepositDecisionEmail>();
    public DbSet<BankDepositMatch> BankDepositMatches => Set<BankDepositMatch>();
    public DbSet<BankDepositCorrection> BankDepositCorrections => Set<BankDepositCorrection>();
    public DbSet<OpeningBalance> OpeningBalances => Set<OpeningBalance>();
    public DbSet<UnitOpeningEntry> UnitOpeningEntries => Set<UnitOpeningEntry>();
    public DbSet<SettingVersion> SettingVersions => Set<SettingVersion>();
    public DbSet<SettingDecision> SettingDecisions => Set<SettingDecision>();
    public DbSet<SettingResolution> SettingResolutions => Set<SettingResolution>();
    public DbSet<SettingSnapshot> SettingSnapshots => Set<SettingSnapshot>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<AuditHead> AuditHeads => Set<AuditHead>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<PrivacyAcknowledgment> PrivacyAcknowledgments => Set<PrivacyAcknowledgment>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.AddInterceptors(new TenantTransactionInterceptor(scope, auditContext ?? new AuditContext()));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("komunidad");
        var association = modelBuilder.Entity<Association>();
        association.ToTable("associations", table =>
        {
            table.HasCheckConstraint("ck_associations_type", "association_type IN ('Hoa', 'Condominium')");
            table.HasCheckConstraint("ck_associations_name", "length(btrim(name)) > 0");
            table.HasCheckConstraint("ck_associations_tenant", "tenant_id <> '00000000-0000-0000-0000-000000000000'::uuid");
        });
        association.HasKey(x => x.TenantId);
        association.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        association.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        association.Property(x => x.Type).HasColumnName("association_type")
            .HasConversion<string>().HasMaxLength(20).IsRequired();
        association.HasQueryFilter(x => x.TenantId == CurrentTenantId);

        const string developerStaff = "('DeveloperProjectManager', 'DeveloperTurnoverOfficer', 'DeveloperAccounting', 'DeveloperCustomerCare')";
        var membership = modelBuilder.Entity<Membership>();
        membership.ToTable("memberships", table =>
        {
            table.HasCheckConstraint("ck_membership_dates", "ends_at IS NULL OR ends_at > starts_at");
            table.HasCheckConstraint("ck_membership_role",
                "role IN ('AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative', 'Support', 'Owner', 'AuthorizedRepresentative', 'Resident', 'Guard', 'Vendor')" +
                $" OR role IN {developerStaff}");
            table.HasCheckConstraint("ck_membership_officer_term",
                "role IN ('Owner', 'AuthorizedRepresentative', 'Resident', 'Guard', 'Vendor') OR ends_at IS NOT NULL");
        });
        membership.HasKey(x => new { x.TenantId, x.UserId, x.Role });
        membership.Property(x => x.TenantId).HasColumnName("tenant_id");
        membership.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        membership.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        membership.Property(x => x.UserId).HasColumnName("user_id");
        membership.Property(x => x.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(40);
        membership.Property(x => x.StartsAt).HasColumnName("starts_at");
        membership.Property(x => x.EndsAt).HasColumnName("ends_at");
        membership.Property(x => x.IsRevoked).HasColumnName("is_revoked");
        membership.Property(x => x.ChangeReason).HasColumnName("change_reason").HasMaxLength(40).HasDefaultValue("system");
        membership.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        membership.HasQueryFilter(x => x.TenantId == CurrentTenantId);

        var turnover = modelBuilder.Entity<OfficerTurnover>();
        turnover.ToTable("officer_turnovers", table =>
        {
            table.HasCheckConstraint("ck_turnover_participants", "outgoing_user_id <> successor_user_id");
            table.HasCheckConstraint("ck_turnover_dates", "successor_ends_at > effective_at AND (cancelled_at IS NULL OR cancelled_at < effective_at)");
        });
        turnover.HasKey(x => new { x.TenantId, x.Id });
        turnover.Property(x => x.TenantId).HasColumnName("tenant_id");
        turnover.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        turnover.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        turnover.Property(x => x.OutgoingUserId).HasColumnName("outgoing_user_id");
        turnover.Property(x => x.SuccessorUserId).HasColumnName("successor_user_id");
        turnover.Property(x => x.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(40);
        turnover.Property(x => x.EffectiveAt).HasColumnName("effective_at");
        turnover.Property(x => x.SuccessorEndsAt).HasColumnName("successor_ends_at");
        turnover.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        turnover.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        turnover.HasIndex(x => new { x.TenantId, x.OutgoingUserId, x.Role, x.EffectiveAt }).IsUnique()
            .HasFilter("cancelled_at IS NULL");
        turnover.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        turnover.HasQueryFilter(x => x.TenantId == CurrentTenantId);

        var audit = modelBuilder.Entity<AuditEvent>();
        audit.ToTable("audit_events");
        audit.HasKey(x => new { x.TenantId, x.Sequence });
        audit.Property(x => x.TenantId).HasColumnName("tenant_id");
        audit.Property(x => x.Sequence).HasColumnName("sequence").ValueGeneratedNever();
        audit.Property(x => x.Payload).HasColumnName("payload");
        audit.Property(x => x.PreviousHash).HasColumnName("previous_hash").HasMaxLength(64);
        audit.Property(x => x.Hash).HasColumnName("hash").HasMaxLength(64);
        audit.HasQueryFilter(x => x.TenantId == CurrentTenantId);

        var head = modelBuilder.Entity<AuditHead>();
        head.ToTable("audit_heads");
        head.HasKey(x => x.TenantId);
        head.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        head.Property(x => x.Sequence).HasColumnName("sequence");
        head.Property(x => x.Hash).HasColumnName("hash").HasMaxLength(64);
        head.HasQueryFilter(x => x.TenantId == CurrentTenantId);

        var invitation = modelBuilder.Entity<Invitation>();
        invitation.ToTable("invitations", table =>
        {
            table.HasCheckConstraint("ck_invitation_dates", "expires_at > issued_at AND expires_at <= issued_at + interval '7 days' AND (ends_at IS NULL OR ends_at > starts_at)");
            table.HasCheckConstraint("ck_invitation_status", "NOT (accepted_at IS NOT NULL AND revoked_at IS NOT NULL) AND (accepted_at IS NULL) = (accepted_by IS NULL)");
            table.HasCheckConstraint("ck_invitation_hashes", "token_hash ~ '^[0-9a-f]{64}$' AND recipient_hash ~ '^[0-9a-f]{64}$' AND notice_hash ~ '^[0-9a-f]{64}$'");
            table.HasCheckConstraint("ck_invitation_role", "role IN ('AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative', 'Owner', 'Resident', 'Guard', 'AuthorizedRepresentative')" +
                $" OR role IN {developerStaff}");
            table.HasCheckConstraint("ck_invitation_officer_term", "role IN ('Owner', 'Resident', 'Guard') OR ends_at IS NOT NULL");
            table.HasCheckConstraint("ck_invitation_purpose",
                $"(issued_by IS NOT NULL AND purpose IN ('onboarding', 'officer_turnover', 'role_change') AND role NOT IN {developerStaff}) OR " +
                $"(issued_by IS NOT NULL AND purpose = 'developer_team' AND role IN {developerStaff}) OR " +
                "(issued_by IS NULL AND purpose = 'association_bootstrap' AND role = 'AssociationAdmin') OR " +
                "(issued_by IS NOT NULL AND purpose = 'developer_buyer' AND role = 'Owner' AND ends_at IS NULL)");
            table.HasCheckConstraint("ck_invitation_buyer_unit", "(purpose = 'developer_buyer') = (unit_id IS NOT NULL)");
        });
        invitation.HasKey(x => new { x.TenantId, x.Id });
        invitation.Property(x => x.TenantId).HasColumnName("tenant_id");
        invitation.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        invitation.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        invitation.Property(x => x.RecipientCiphertext).HasColumnName("recipient_ciphertext");
        invitation.Property(x => x.RecipientHash).HasColumnName("recipient_hash").HasMaxLength(64);
        invitation.Property(x => x.TargetUserId).HasColumnName("target_user_id");
        invitation.Property(x => x.UnitId).HasColumnName("unit_id");
        invitation.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
        invitation.Property(x => x.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(40);
        invitation.Property(x => x.IssuedBy).HasColumnName("issued_by");
        invitation.Property(x => x.IssuedAt).HasColumnName("issued_at");
        invitation.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        invitation.Property(x => x.StartsAt).HasColumnName("starts_at");
        invitation.Property(x => x.EndsAt).HasColumnName("ends_at");
        invitation.Property(x => x.Purpose).HasColumnName("purpose").HasMaxLength(40);
        invitation.Property(x => x.NoticeVersion).HasColumnName("notice_version").HasMaxLength(80);
        invitation.Property(x => x.NoticeHash).HasColumnName("notice_hash").HasMaxLength(64);
        invitation.Property(x => x.AcceptedBy).HasColumnName("accepted_by");
        invitation.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        invitation.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        invitation.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        invitation.HasIndex(x => new { x.TenantId, x.RecipientHash, x.Role }).IsUnique()
            .HasFilter("unit_id IS NULL AND accepted_at IS NULL AND revoked_at IS NULL");
        invitation.HasIndex(x => new { x.TenantId, x.UnitId }, "IX_invitations_pending_buyer_unit").IsUnique()
            .HasFilter("unit_id IS NOT NULL AND accepted_at IS NULL AND revoked_at IS NULL");
        invitation.HasIndex(x => x.TenantId, "IX_invitations_pending_bootstrap").IsUnique()
            .HasFilter("issued_by IS NULL AND accepted_at IS NULL AND revoked_at IS NULL");
        invitation.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        invitation.HasOne<DeveloperInventoryUnit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId })
            .OnDelete(DeleteBehavior.Restrict);
        invitation.HasQueryFilter(x => x.TenantId == CurrentTenantId);

        var acknowledgment = modelBuilder.Entity<PrivacyAcknowledgment>();
        acknowledgment.ToTable("privacy_acknowledgments");
        acknowledgment.HasKey(x => new { x.TenantId, x.UserId, x.NoticeVersion });
        acknowledgment.Property(x => x.TenantId).HasColumnName("tenant_id");
        acknowledgment.Property(x => x.UserId).HasColumnName("user_id");
        acknowledgment.Property(x => x.NoticeVersion).HasColumnName("notice_version").HasMaxLength(80);
        acknowledgment.Property(x => x.NoticeHash).HasColumnName("notice_hash").HasMaxLength(64);
        acknowledgment.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        acknowledgment.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        acknowledgment.HasQueryFilter(x => x.TenantId == CurrentTenantId);

        var unit = modelBuilder.Entity<Unit>();
        unit.ToTable("units", table =>
        {
            table.HasCheckConstraint("ck_unit_code", "code ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
            table.HasCheckConstraint("ck_unit_area", "area_sqm > 0");
        });
        unit.HasKey(x => new { x.TenantId, x.Id });
        unit.Property(x => x.TenantId).HasColumnName("tenant_id");
        unit.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        unit.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        unit.Property(x => x.Code).HasColumnName("code").HasMaxLength(64);
        unit.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        unit.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        unit.HasOne<Association>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        unit.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        PropertyModel.Configure(modelBuilder, this);
        BillableSpaceModel.Configure(modelBuilder, this);
        BillingRateModel.Configure(modelBuilder, this);
        BillingRunModel.Configure(modelBuilder, this);
        PenaltyModel.Configure(modelBuilder, this);
        ExpenseModel.Configure(modelBuilder, this);
        MaintenanceModel.Configure(modelBuilder, this);
        VendorModel.Configure(modelBuilder, this);
        DeveloperProjectModel.Configure(modelBuilder, this);
        DeveloperHandoverReviewModel.Configure(modelBuilder, this);
        BudgetModel.Configure(modelBuilder, this);
        ComplianceModel.Configure(modelBuilder, this);
        AnnouncementModel.Configure(modelBuilder, this);
        AnnualReconciliationModel.Configure(modelBuilder, this);
        AnnualStatementPackageModel.Configure(modelBuilder, this);
        CertifiedMemberRosterModel.Configure(modelBuilder, this);
        PrivacyRequestModel.Configure(modelBuilder, this);
        SandboxCheckoutModel.Configure(modelBuilder, this);
        VisitorPassModel.Configure(modelBuilder, this);
        TransparencyDocumentModel.Configure(modelBuilder, this);
        ChargeDisputeModel.Configure(modelBuilder, this);
        PaymentPlanModel.Configure(modelBuilder, this);
        OfficePaymentModel.Configure(modelBuilder, this);
        BankDepositModel.Configure(modelBuilder, this);
        BillingContactModel.Configure(modelBuilder, this);
        OpeningBalanceModel.Configure(modelBuilder, this);

        var grant = modelBuilder.Entity<UnitGrant>();
        grant.ToTable("unit_grants", table =>
        {
            table.HasCheckConstraint("ck_unit_grant_role", "role IN ('Owner', 'Resident', 'AuthorizedRepresentative')");
            table.HasCheckConstraint("ck_unit_grant_dates", "(role = 'Owner' OR ends_at IS NOT NULL) AND (ends_at IS NULL OR ends_at > starts_at)");
        });
        grant.HasKey(x => new { x.TenantId, x.Id });
        grant.Property(x => x.TenantId).HasColumnName("tenant_id");
        grant.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        grant.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        grant.Property(x => x.UnitId).HasColumnName("unit_id");
        grant.Property(x => x.UserId).HasColumnName("user_id");
        grant.Property(x => x.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(40);
        grant.Property(x => x.StartsAt).HasColumnName("starts_at");
        grant.Property(x => x.EndsAt).HasColumnName("ends_at");
        grant.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        grant.HasIndex(x => new { x.TenantId, x.UnitId, x.Sequence }).IsUnique();
        grant.HasIndex(x => new { x.TenantId, x.UserId, x.Role, x.UnitId });
        grant.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, Id = x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        grant.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId, x.Role }).OnDelete(DeleteBehavior.Restrict);
        grant.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        SettingsModel.Configure(modelBuilder, this);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateTenantWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateTenantWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ValidateTenantWrites()
    {
        if (ChangeTracker.Entries().Any(x => x.Entity is AuditEvent or AuditHead &&
            x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Audit records can only be appended by database audit functions.");
        }
        if (CurrentTenantId is null || Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Tenant writes require a tenant and an explicit transaction.");
        }

        foreach (var entry in ChangeTracker.Entries<Association>()
                     .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (entry.Entity.TenantId != CurrentTenantId ||
                (entry.State != EntityState.Added && entry.Property(x => x.TenantId).OriginalValue != CurrentTenantId))
            {
                throw new InvalidOperationException("A tenant cannot write another association's records.");
            }
        }
        foreach (var entry in ChangeTracker.Entries<Membership>()
                     .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (entry.Entity.TenantId != CurrentTenantId ||
                (entry.State != EntityState.Added && entry.Property(x => x.TenantId).OriginalValue != CurrentTenantId))
            {
                throw new InvalidOperationException("A tenant cannot write another association's memberships.");
            }
        }
        foreach (var entry in ChangeTracker.Entries().Where(x => x.Entity is Invitation or PrivacyAcknowledgment or OfficerTurnover or Unit or UnitGrant
                         or PropertyNode or PropertyPerson or UnitOccupancy or PropertyImport or BillableSpace
                         or BillingRate or BillingRateResolution or BillingRun or StatementDelivery or StatementEmailAttempt or StatementSmsAttempt
                         or DuesChargeEntry or DuesReversal or ChargeDispute or PenaltyRun or PenaltyEntry or PenaltyCredit or AssociationExpense or AnnualBudget or PaymentPlan or OfficePayment
                         or OfficePaymentReversal or BankDeposit or BankDepositDecision or BankDepositMatch or BankDepositCorrection
                         or BillingContact or DepositDecisionEmail or AnnouncementEmailAttempt or AnnouncementSmsAttempt or AnnualReconciliation or AnnualStatementPackage or CertifiedMemberRoster or PrivacyRequestEmailAttempt
                         or ResidentConsent or ResidentMobileContact or SandboxCheckout or VisitorPass or VisitorCodeKey or GateEntry or GateExit
                         or OpeningBalance or UnitOpeningEntry
                         or SettingVersion or SettingDecision or SettingResolution or SettingSnapshot &&
                     x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if ((Guid)entry.Property("TenantId").CurrentValue! != CurrentTenantId ||
                (entry.State != EntityState.Added && (Guid)entry.Property("TenantId").OriginalValue! != CurrentTenantId))
            {
                throw new InvalidOperationException("A tenant cannot change another association's records.");
            }
            if (entry.Entity is PrivacyAcknowledgment or SettingVersion or SettingDecision or SettingSnapshot &&
                entry.State != EntityState.Added)
            {
                throw new InvalidOperationException("Acknowledgments and configuration history are append-only.");
            }
        }
    }
}
