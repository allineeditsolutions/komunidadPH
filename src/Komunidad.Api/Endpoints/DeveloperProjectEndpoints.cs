using System.Security.Cryptography;
using Komunidad.Api.Security;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class DeveloperProjectEndpoints
{
    internal static void MapDeveloperProjectEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/developer/projects", async (HttpContext context, AssociationHosts hosts,
            IConfiguration configuration, IPrivacyNoticeProvider notices, AdministrationActor actor,
            DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            if (!actor.CompletedMfa || hosts.Find(context.Request.Host.Host) is not null)
            {
                return ApiErrors.Problem(403, "tenant.access_denied");
            }
            var notice = configuration.GetValue<bool>("Privacy:RequireAcknowledgment") ? notices.GetCurrent() : null;
            return Results.Ok(await service.ReadPortfolioAsync(notice, ct));
        }).RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();

        var team = app.MapGroup("/api/v1/developer/team").RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        team.MapGet("", async (HttpContext context, AssociationHosts hosts, IConfiguration configuration,
            IPrivacyNoticeProvider notices, AdministrationActor actor, DeveloperTeamAdministration service, CancellationToken ct) =>
        {
            if (!actor.CompletedMfa || hosts.Find(context.Request.Host.Host) is not null)
            {
                return ApiErrors.Problem(403, "tenant.access_denied");
            }
            var notice = configuration.GetValue<bool>("Privacy:RequireAcknowledgment") ? notices.GetCurrent() : null;
            return Results.Ok(await service.ReadAsync(notice, ct));
        });
        team.MapPost("/invitations", async (DeveloperTeamInviteRequest request, HttpContext context, AssociationHosts hosts,
            IConfiguration configuration, InvitationService invitations, CancellationToken ct) =>
        {
            if (hosts.Find(context.Request.Host.Host) is not null) { return ApiErrors.Problem(403, "tenant.access_denied"); }
            return Results.Json(await invitations.InviteDeveloperTeamAsync(request,
                configuration.GetValue<bool>("Privacy:RequireAcknowledgment"), ct), statusCode: 201);
        });

        var manage = new TenantPermission(RolePermissions.DeveloperProjectsManage);
        var projects = app.MapGroup("/api/v1/associations/{tenantId:guid}/developer-project")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        projects.MapGet("", async (DeveloperProjectAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadAsync(ct))).WithMetadata(new TenantPermission(RolePermissions.DeveloperProjectsRead));
        projects.MapGet("/buyer-invitations", async (long? after, string? search, HttpContext context, IConfiguration configuration,
            AssociationHosts hosts, InvitationService service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var directory = await service.ReadBuyerUnitsAsync(after ?? 0, search, ct);
            return Results.Ok(directory with { CanEmail = InvitationEmail.TryRelay(configuration, context, hosts, out _, out _) });
        }).WithMetadata(manage);
        projects.MapPost("/buyer-invitations", IssueBuyerInvitationAsync).WithMetadata(manage).RequireRateLimiting("invitation-email");
        projects.MapGet("/readiness", async (DeveloperProjectAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadReadinessAsync(ct))).WithMetadata(new TenantPermission(RolePermissions.DeveloperProjectsRead));
        var handover = projects.MapGroup("/handover").WithMetadata(new TenantPermission(RolePermissions.DeveloperHandoverRead));
        handover.MapGet("", async (HttpContext context, DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadHandoverAsync(ct));
        });
        handover.MapPost("/export", async (HttpContext context, DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            var snapshot = await service.ExportHandoverAsync(ct);
            var contents = Reports.DeveloperHandoverArchive.Build(snapshot);
            await service.RecordHandoverExportAsync(snapshot.Preview, Convert.ToHexStringLower(SHA256.HashData(contents)), ct);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(contents, "application/zip",
                $"handover-{snapshot.Preview.TenantId:N}-{snapshot.Preview.ProjectDate:yyyy-MM-dd}.zip");
        });
        var reviews = handover.MapGroup("/reviews").WithMetadata(new TenantPermission(RolePermissions.DeveloperHandoverReview));
        reviews.MapGet("", async (long? before, HttpContext context, DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadHandoverReviewsAsync(before, ct));
        });
        reviews.MapPost("", async (PinDeveloperHandover request, DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            var snapshot = await service.CaptureBoardPackageAsync(ct);
            await service.PinBoardPackageAsync(request.Id, snapshot, Reports.DeveloperHandoverArchive.Build(snapshot), ct);
            return Results.NoContent();
        });
        reviews.MapPost("/{id:guid}/download", async (Guid id, HttpContext context, DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            var archive = await service.DownloadBoardPackageAsync(id, ct);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(archive, "application/zip", $"handover-board-review-{id:N}.zip");
        });
        reviews.MapPut("/{id:guid}/certification", async (Guid id, CertifyDeveloperHandover request,
            DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            await service.CertifyHandoverAsync(id, request, ct);
            return Results.NoContent();
        });
        reviews.MapPost("/{id:guid}/sign", async (Guid id, SignDeveloperHandover request,
            DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            await service.SignHandoverAsync(id, request, ct);
            return Results.NoContent();
        });
        projects.MapGet("/inventory", async (long? after, string? search, DeveloperProjectAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadInventoryAsync(after ?? 0, search, ct)))
            .WithMetadata(new TenantPermission(RolePermissions.DeveloperInventoryRead));
        projects.MapPut("/inventory/{unitId:guid}", async (Guid unitId, DeveloperInventoryChange request,
            DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            await service.SaveInventoryAsync(unitId, request, ct);
            return Results.NoContent();
        }).WithMetadata(new TenantPermission(RolePermissions.DeveloperInventoryEdit));
        projects.MapGet("/inventory/{unitId:guid}/payments", async (Guid unitId, DeveloperProjectAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadDeveloperPaymentsAsync(unitId, ct)))
            .WithMetadata(new TenantPermission(RolePermissions.DeveloperInventoryRead));
        projects.MapPost("/inventory/{unitId:guid}/payments", async (Guid unitId, PostOfficePaymentRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.PostOfficePaymentAsync(unitId, request, ct, developerDues: true)))
            .WithMetadata(new TenantPermission(RolePermissions.OfficePaymentsPost));
        projects.MapPost("/inventory/{unitId:guid}/payments/{paymentId:guid}/reverse", async (Guid unitId, Guid paymentId,
            ReverseOfficePaymentRequest request, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReverseOfficePaymentAsync(unitId, paymentId, request, ct, developerDues: true)))
            .WithMetadata(new TenantPermission(RolePermissions.OfficePaymentsReverse));
        projects.MapPut("/readiness/{item}", async (string item, SaveDeveloperReadiness request,
            DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            await service.SaveReadinessAsync(item, request, ct);
            return Results.NoContent();
        }).WithMetadata(new TenantPermission(RolePermissions.DeveloperReadinessEdit));
        projects.MapPost("", async (SaveDeveloperProject request, HttpContext context, AssociationHosts hosts,
            DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            if (hosts.Find(context.Request.Host.Host) is not null) { return ApiErrors.Problem(403, "tenant.access_denied"); }
            await service.ProvisionAsync(request, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
        projects.MapPut("", async (Guid tenantId, SaveDeveloperProject request, DeveloperProjectAdministration service, CancellationToken ct) =>
        {
            await service.UpdateAsync(request with { Id = tenantId }, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
    }

    private static async Task<IResult> IssueBuyerInvitationAsync(DeveloperBuyerRequest request, HttpContext context,
        IConfiguration configuration, AssociationHosts hosts, InvitationService service, IInvitationMailTransport transport,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (request.Email is null)
        {
            var issued = await service.InviteBuyerAsync(request, ct);
            return Results.Json(issued.Invitation, statusCode: 201);
        }
        if (!InvitationEmail.TryAddress(request.Email, out var recipient))
        {
            return ApiErrors.Problem(400, "invitation.invalid_email");
        }
        if (!InvitationEmail.TryRelay(configuration, context, hosts, out var origin, out var from))
        {
            return ApiErrors.Problem(503, "invitation.email_unavailable");
        }
        var buyer = await service.InviteBuyerAsync(request, ct);
        return await InvitationEmail.DeliverAsync(buyer.Invitation, request.Username, origin!, from!, recipient!, transport,
            $"You've been invited to use KomunidadPH for unit {buyer.UnitCode} in {buyer.ProjectName}.", ct);
    }
}
