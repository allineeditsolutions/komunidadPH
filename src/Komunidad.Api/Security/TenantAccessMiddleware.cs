using System.Security.Claims;
using Komunidad.Application.Tenancy;
using Komunidad.Application.Audit;
using Komunidad.Application.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Security;

public sealed record TenantPermission(string Permission, bool RequiresCurrentNotice = true);
public sealed record VerifiedTenant(TenantScope Scope);

public sealed class TenantAccessMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext context, ITenantAccessService access, AssociationHosts hosts)
    {
        var requirement = context.GetEndpoint()?.Metadata.GetMetadata<TenantPermission>();
        if (requirement is null) { await next(context); return; }
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await ApiErrors.Problem(401, "auth.required").ExecuteAsync(context);
            return;
        }
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !Guid.TryParse(context.Request.RouteValues["tenantId"]?.ToString(), out var tenantId) ||
            (hosts.Find(context.Request.Host.Host) is { } boundTenant && boundTenant != tenantId) ||
            !await access.CanAccessAsync(tenantId, userId, context.User.HasClaim("amr", "mfa"),
                requirement.Permission, context.RequestAborted))
        {
            // Identical response for absent tenant, absent membership, missing MFA, and missing permission.
            await context.RequestServices.GetRequiredService<ISecurityEventWriter>()
                .RecordAsync("tenant.access_denied", userId == Guid.Empty ? null : userId,
                    Guid.TryParse(context.Request.RouteValues["tenantId"]?.ToString(), out var candidate) ? candidate : null,
                    context.RequestAborted);
            await ApiErrors.Problem(403, "tenant.access_denied").ExecuteAsync(context);
            return;
        }
        context.Features.Set(new VerifiedTenant(new TenantScope(tenantId)));
        if (requirement.RequiresCurrentNotice && configuration.GetValue<bool>("Privacy:RequireAcknowledgment"))
        {
            PrivacyNotice notice;
            try { notice = context.RequestServices.GetRequiredService<IPrivacyNoticeProvider>().GetCurrent(); }
            catch (AdministrationException error) when (error.Kind == AdministrationError.Unavailable)
            {
                await ApiErrors.Problem(503, "privacy.notice_unavailable").ExecuteAsync(context);
                return;
            }
            var acknowledgments = context.RequestServices.GetRequiredService<PrivacyAcknowledgments>();
            if (!await acknowledgments.HasCurrentAsync(userId, notice, context.RequestAborted))
            {
                await ApiErrors.Problem(403, "privacy.acknowledgment_required").ExecuteAsync(context);
                return;
            }
        }
        await context.RequestServices.GetRequiredService<ITenantAccessRecorder>().RecordAsync(tenantId, context.RequestAborted);
        await next(context);
    }
}
