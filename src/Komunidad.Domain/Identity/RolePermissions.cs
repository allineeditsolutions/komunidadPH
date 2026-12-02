namespace Komunidad.Domain.Identity;

public static class RolePermissions
{
    public const string AssociationRead = "association.read";
    public const string TenantManage = "tenant.manage";
    public const string AuditRead = "audit.read";
    public const string UsersManage = "users.manage";
    public const string PrivacyAcknowledge = "privacy.acknowledge";
    public const string UnitRead = "unit.read";
    public const string SettingsRead = "settings.read";
    public const string SettingsManage = "settings.manage";
    public const string SettingsApprove = "settings.sensitive.approve";
    public const string OpeningBalancesRead = "opening_balances.read";
    public const string OpeningBalancesSignOff = "opening_balances.sign_off";
    public const string BillingRatesRead = "billing_rates.read";
    public const string BillingRatesPropose = "billing_rates.propose";
    public const string BillingRunsPost = "billing_runs.post";
    public const string UnitStatementsRead = "unit_statements.read";
    public const string DuesChargesReverse = "dues_charges.reverse";
    public const string ChargeDisputesReview = "charge_disputes.review";
    public const string PaymentPlansManage = "payment_plans.manage";
    public const string OfficePaymentsPost = "office_payments.post";
    public const string OfficePaymentsReverse = "office_payments.reverse";
    public const string BankDepositsReview = "bank_deposits.review";
    public const string BankDepositsReconcile = "bank_deposits.reconcile";
    public const string FinanceDashboardRead = "finance_dashboard.read";
    public const string ExpensesRead = "expenses.read";
    public const string ExpensesSubmit = "expenses.submit";
    public const string BudgetsRead = "budgets.read";
    public const string BudgetsPropose = "budgets.propose";
    public const string BudgetsDecide = "budgets.decide";
    public const string FinanceReportsRead = "finance_reports.read";
    public const string AnnualReconciliationSubmit = "annual_reconciliation.submit";
    public const string AnnualReconciliationDecide = "annual_reconciliation.decide";
    public const string UnitStandingReportsRead = "unit_standing_reports.read";
    public const string MemberRosterExport = "member_roster.export";
    public const string TransparencyRead = "transparency.read";
    public const string TransparencyPublish = "transparency.publish";
    public const string ComplianceRead = "compliance.read";
    public const string ComplianceManage = "compliance.manage";
    public const string AnnouncementsRead = "announcements.read";
    public const string AnnouncementsPublish = "announcements.publish";
    public const string VisitorPassesSelf = "visitor_passes.self";
    public const string GateOperate = "gate.operate";
    public const string MaintenanceSelf = "maintenance.self";
    public const string MaintenanceReview = "maintenance.review";
    public const string VendorsRead = "vendors.read";
    public const string DeveloperProjectsManage = "developer.projects.manage";
    public const string DeveloperProjectsRead = "developer.projects.read";
    public const string DeveloperReadinessEdit = "developer.readiness.edit";
    public const string DeveloperInventoryRead = "developer.inventory.read";
    public const string DeveloperInventoryEdit = "developer.inventory.edit";
    public const string DeveloperHandoverRead = "developer.handover.read";
    public const string DeveloperHandoverReview = "developer.handover.review";

    public static bool IsDeveloperStaff(AssociationRole role) => role is AssociationRole.DeveloperProjectManager
        or AssociationRole.DeveloperTurnoverOfficer or AssociationRole.DeveloperAccounting or AssociationRole.DeveloperCustomerCare;
    public const string PrivacyRequestsSelf = "privacy_requests.self";
    public const string PrivacyRequestsReview = "privacy_requests.review";

    public static bool RequiresMfa(AssociationRole role) => role is
        AssociationRole.AssociationAdmin or AssociationRole.Treasurer or
        AssociationRole.BuildingAdministrator or AssociationRole.AdminStaff or
        AssociationRole.BoardMember or AssociationRole.AuditCommittee or
        AssociationRole.PropertyManager or AssociationRole.DeveloperRepresentative or AssociationRole.Support || IsDeveloperStaff(role);

    public static bool Grants(AssociationRole role, string permission) => Enum.IsDefined(role) && (permission switch
    {
        AssociationRead => role is not AssociationRole.Vendor and not AssociationRole.AuthorizedRepresentative,
        TenantManage => role is AssociationRole.AssociationAdmin or AssociationRole.PropertyManager
            or AssociationRole.DeveloperRepresentative,
        AuditRead => role is AssociationRole.AssociationAdmin or AssociationRole.AuditCommittee,
        PrivacyAcknowledge => true,
        UnitRead => UsesUnitGrant(role) || Grants(role, TenantManage),
        SettingsRead => Grants(role, SettingsManage) || Grants(role, SettingsApprove),
        SettingsManage => Grants(role, TenantManage),
        SettingsApprove => role is AssociationRole.AssociationAdmin or AssociationRole.BoardMember,
        OpeningBalancesRead => role == AssociationRole.Treasurer || Grants(role, TenantManage),
        OpeningBalancesSignOff => role == AssociationRole.Treasurer,
        BillingRatesRead => role == AssociationRole.BoardMember || Grants(role, BillingRatesPropose),
        BillingRatesPropose => role == AssociationRole.Treasurer || Grants(role, TenantManage),
        BillingRunsPost => role == AssociationRole.Treasurer,
        UnitStatementsRead => role is AssociationRole.Treasurer or AssociationRole.Owner or AssociationRole.Resident || Grants(role, TenantManage),
        DuesChargesReverse => role == AssociationRole.Treasurer,
        ChargeDisputesReview => role is AssociationRole.Treasurer or AssociationRole.BoardMember,
        PaymentPlansManage => role is AssociationRole.Treasurer or AssociationRole.PropertyManager,
        OfficePaymentsPost => role is AssociationRole.Treasurer or AssociationRole.PropertyManager,
        OfficePaymentsReverse => role == AssociationRole.Treasurer,
        BankDepositsReview => role is AssociationRole.Treasurer or AssociationRole.PropertyManager,
        BankDepositsReconcile => role == AssociationRole.Treasurer,
        ExpensesRead => role is AssociationRole.Treasurer or AssociationRole.BoardMember,
        ExpensesSubmit => role == AssociationRole.Treasurer,
        BudgetsRead => role is AssociationRole.Treasurer or AssociationRole.BoardMember or AssociationRole.AuditCommittee,
        BudgetsPropose => role == AssociationRole.Treasurer,
        BudgetsDecide => role == AssociationRole.BoardMember,
        FinanceReportsRead => role is AssociationRole.Treasurer or AssociationRole.BoardMember or AssociationRole.AuditCommittee,
        AnnualReconciliationSubmit => role == AssociationRole.Treasurer,
        AnnualReconciliationDecide => role == AssociationRole.BoardMember,
        UnitStandingReportsRead => role == AssociationRole.BoardMember,
        MemberRosterExport => role == AssociationRole.BoardMember,
        TransparencyRead => role is AssociationRole.Owner or AssociationRole.Resident or AssociationRole.AssociationAdmin
            or AssociationRole.Treasurer or AssociationRole.BoardMember or AssociationRole.AuditCommittee,
        TransparencyPublish => role == AssociationRole.BoardMember,
        ComplianceRead => role == AssociationRole.Treasurer || Grants(role, ComplianceManage),
        ComplianceManage => role is AssociationRole.AssociationAdmin or AssociationRole.BoardMember or AssociationRole.PropertyManager,
        AnnouncementsRead => role is AssociationRole.Owner or AssociationRole.Resident or AssociationRole.PropertyManager ||
            Grants(role, AnnouncementsPublish),
        AnnouncementsPublish => role is AssociationRole.AssociationAdmin or AssociationRole.Treasurer or AssociationRole.BoardMember,
        VisitorPassesSelf => role is AssociationRole.Owner or AssociationRole.Resident,
        GateOperate => role == AssociationRole.Guard,
        MaintenanceSelf => role is AssociationRole.Owner or AssociationRole.Resident,
        MaintenanceReview => role is AssociationRole.AssociationAdmin or AssociationRole.PropertyManager
            or AssociationRole.BuildingAdministrator or AssociationRole.AdminStaff,
        VendorsRead => role == AssociationRole.Treasurer || Grants(role, MaintenanceReview),
        DeveloperProjectsManage => role == AssociationRole.DeveloperRepresentative,
        DeveloperProjectsRead => role == AssociationRole.DeveloperRepresentative || IsDeveloperStaff(role),
        DeveloperReadinessEdit => role is AssociationRole.DeveloperRepresentative or AssociationRole.DeveloperTurnoverOfficer,
        DeveloperInventoryRead => role is AssociationRole.DeveloperRepresentative or AssociationRole.DeveloperProjectManager or
            AssociationRole.DeveloperAccounting or AssociationRole.Treasurer or AssociationRole.PropertyManager,
        DeveloperInventoryEdit => role == AssociationRole.DeveloperRepresentative,
        DeveloperHandoverRead => role is AssociationRole.DeveloperRepresentative or AssociationRole.DeveloperTurnoverOfficer
            or AssociationRole.AssociationAdmin or AssociationRole.BoardMember or AssociationRole.Treasurer or AssociationRole.AuditCommittee,
        DeveloperHandoverReview => role is AssociationRole.BoardMember or AssociationRole.Treasurer or AssociationRole.AssociationAdmin,
        PrivacyRequestsSelf => role is AssociationRole.Owner or AssociationRole.Resident,
        PrivacyRequestsReview => role == AssociationRole.AssociationAdmin,
        FinanceDashboardRead => role is AssociationRole.AssociationAdmin or AssociationRole.Treasurer or
            AssociationRole.BoardMember or AssociationRole.PropertyManager,
        UsersManage => role is AssociationRole.AssociationAdmin or AssociationRole.PropertyManager
            or AssociationRole.DeveloperRepresentative,
        _ => false
    });

    public static bool CanAssign(AssociationRole administratorRole, AssociationRole targetRole)
        => Enum.IsDefined(targetRole) && !IsDeveloperStaff(targetRole) && targetRole is not AssociationRole.Support
            and not AssociationRole.Vendor &&
           (administratorRole == AssociationRole.AssociationAdmin ||
            (administratorRole is AssociationRole.PropertyManager or AssociationRole.DeveloperRepresentative &&
             targetRole is AssociationRole.Owner or AssociationRole.Resident or AssociationRole.Guard));

    public static bool UsesUnitGrant(AssociationRole role) => role is
        AssociationRole.Owner or AssociationRole.Resident or AssociationRole.AuthorizedRepresentative;
}
