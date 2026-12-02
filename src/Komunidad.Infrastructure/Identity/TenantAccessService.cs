using System.Data;
using Komunidad.Application.Audit;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class TenantAccessService(
    DbContextOptions<KomunidadDbContext> options, TimeProvider clock) : ITenantAccessService
{
    public async Task<bool> CanAccessAsync(Guid tenantId, Guid userId, bool completedMfa,
        string permission, CancellationToken cancellationToken)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty) { return false; }
        // Candidate scope is limited to membership and permission checks for the authenticated user.
        // It is never published to the request until these checks pass.
        await using var lookup = new KomunidadDbContext(options, new TenantScope(tenantId));
        await using var transaction = await lookup.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var now = clock.GetUtcNow();
        var roles = await AdministrationGuard.ActiveRolesAsync(lookup, userId, now, cancellationToken);

        if (!completedMfa && roles.Any(RolePermissions.RequiresMfa)) { return false; }
        if (permission == RolePermissions.TransparencyRead)
        {
            return await TransparencyAccess.CanReadAsync(lookup, roles, userId, now, cancellationToken);
        }
        if (permission == RolePermissions.AnnouncementsRead)
        {
            return await AnnouncementAccess.CanReadAsync(lookup, roles, userId, now, cancellationToken);
        }
        return (await new SettingsResolver(lookup).GrantingRolesAsync(roles, permission, now, cancellationToken)).Count > 0;
    }

    public async Task<AssociationWorkspace?> ReadWorkspaceAsync(Guid tenantId, Guid userId, bool completedMfa, CancellationToken cancellationToken)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty) { return null; }
        await using var lookup = new KomunidadDbContext(options, new TenantScope(tenantId), new AuditContext(userId));
        await using var transaction = await lookup.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var now = clock.GetUtcNow();
        var roles = await AdministrationGuard.ActiveRolesAsync(lookup, userId, now, cancellationToken);
        if (!completedMfa && roles.Any(RolePermissions.RequiresMfa)) { return null; }
        var members = roles.Any(role => RolePermissions.Grants(role, RolePermissions.UsersManage));
        var units = members && roles.Any(role => RolePermissions.Grants(role, RolePermissions.TenantManage));
        var turnover = members && roles.Contains(AssociationRole.AssociationAdmin);
        var settings = roles.Any(role => RolePermissions.Grants(role, RolePermissions.SettingsRead));
        var approveSettings = roles.Any(role => RolePermissions.Grants(role, RolePermissions.SettingsApprove));
        var resolver = new SettingsResolver(lookup);
        var audit = (await resolver.GrantingRolesAsync(roles, RolePermissions.AuditRead, now, cancellationToken)).Count > 0;
        var unitRoles = await resolver.GrantingRolesAsync(roles, RolePermissions.UnitRead, now, cancellationToken);
        var residentStatements = unitRoles.Contains(AssociationRole.Owner) ||
            (unitRoles.Contains(AssociationRole.Resident) &&
                await UnitBillingAccess.BillToTerms(lookup, userId, now).AnyAsync(cancellationToken));
        var transparency = await TransparencyAccess.CanReadAsync(lookup, roles, userId, now, cancellationToken);
        var announcements = await AnnouncementAccess.CanReadAsync(lookup, roles, userId, now, cancellationToken);
        var requestPrivacy = roles.Any(role => RolePermissions.Grants(role, RolePermissions.PrivacyRequestsSelf));
        var gate = roles.Any(role => RolePermissions.Grants(role, RolePermissions.GateOperate));
        if (!residentStatements && !transparency && !announcements && !requestPrivacy && !gate &&
            !roles.Any(role => role != AssociationRole.Support && RolePermissions.RequiresMfa(role))) { return null; }

        var association = await lookup.Associations.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var projectStage = roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperProjectsRead) ||
                RolePermissions.Grants(role, RolePermissions.DeveloperInventoryRead) ||
                RolePermissions.Grants(role, RolePermissions.DeveloperHandoverRead))
            ? await lookup.DeveloperProjects.Select(row => (ProjectStage?)row.Stage).SingleOrDefaultAsync(cancellationToken) : null;
        return association is null ? null : new AssociationWorkspace(association.Name, association.Type.ToString(),
            roles.Distinct().Order().Select(role => role.ToString()).ToArray(), members, units, turnover, settings, approveSettings, audit,
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.OpeningBalancesRead)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.OpeningBalancesSignOff)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.BillingRatesRead)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.BillingRatesPropose)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.BillingRunsPost)),
            units || roles.Contains(AssociationRole.Treasurer) || residentStatements,
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsPost)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.FinanceDashboardRead)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.ChargeDisputesReview)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.PaymentPlansManage)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.ExpensesRead)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.BudgetsRead)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.FinanceReportsRead)), transparency,
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.ComplianceRead)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.ComplianceManage)), announcements,
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.AnnouncementsPublish)), requestPrivacy,
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.PrivacyRequestsReview)), userId,
            Enum.GetValues<AssociationRole>().Where(target => roles.Any(role => RolePermissions.CanAssign(role, target)))
                .Select(role => role.ToString()).ToArray(), roles.Any(role => RolePermissions.Grants(role, RolePermissions.VisitorPassesSelf)), gate,
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.MaintenanceSelf)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.MaintenanceReview)),
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.VendorsRead)), projectStage.HasValue,
            projectStage is { } stage && DeveloperProjectAdministration.CanOpenHandover(roles, stage));
    }
}
