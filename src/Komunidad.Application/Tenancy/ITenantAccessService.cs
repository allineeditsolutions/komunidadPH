namespace Komunidad.Application.Tenancy;

public sealed record AssociationWorkspace(string Name, string AssociationType, IReadOnlyList<string> Roles,
    bool CanManageMembers, bool CanManageUnits, bool CanManageTurnover, bool CanReadSettings, bool CanApproveSettings, bool CanReadAudit,
    bool CanReadOpeningBalances, bool CanSignOffOpeningBalances, bool CanReadBillingRates, bool CanProposeBillingRates, bool CanPostBillingRuns,
    bool CanReadUnitStatements, bool CanPostOfficePayments, bool CanReadFinanceDashboard, bool CanReviewChargeDisputes,
    bool CanManagePaymentPlans, bool CanReadExpenses, bool CanReadBudgets, bool CanReadFinanceReports, bool CanReadTransparency,
    bool CanReadCompliance, bool CanManageCompliance, bool CanReadAnnouncements, bool CanPublishAnnouncements,
    bool CanSubmitPrivacyRequests, bool CanReviewPrivacyRequests,
    Guid UserId, IReadOnlyList<string> ManageableRoles, bool CanManageVisitorPasses = false, bool CanOperateGate = false,
    bool CanSubmitMaintenance = false, bool CanReviewMaintenance = false, bool CanReadVendors = false, bool HasDeveloperProject = false,
    bool CanReadDeveloperHandover = false);

public interface ITenantAccessService
{
    Task<bool> CanAccessAsync(Guid tenantId, Guid userId, bool completedMfa,
        string permission, CancellationToken cancellationToken);

    Task<AssociationWorkspace?> ReadWorkspaceAsync(Guid tenantId, Guid userId, bool completedMfa, CancellationToken cancellationToken);
}
