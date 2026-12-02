using Komunidad.Api.Security;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Persistence;
using Komunidad.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Api.Endpoints;

public static class AssociationEndpoints
{
    public static void MapAssociationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/associations/portfolio", async (HttpContext context, AssociationHosts hosts,
            IConfiguration configuration, IPrivacyNoticeProvider notices, AdministrationActor actor,
            PropertyPortfolioAdministration portfolio, CancellationToken ct) =>
        {
            if (!actor.CompletedMfa || hosts.Find(context.Request.Host.Host) is not null)
            {
                return ApiErrors.Problem(403, "tenant.access_denied");
            }
            var notice = configuration.GetValue<bool>("Privacy:RequireAcknowledgment") ? notices.GetCurrent() : null;
            return Results.Ok(await portfolio.ReadAsync(notice, ct));
        }).RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        app.MapGet("/api/v1/associations/{tenantId:guid}", ReadAssociationAsync)
            .RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.AssociationRead));
        app.MapGet("/api/v1/associations/{tenantId:guid}/workspace", async (Guid tenantId, AdministrationActor actor,
            ITenantAccessService access, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var workspace = await access.ReadWorkspaceAsync(tenantId, actor.UserId.GetValueOrDefault(), actor.CompletedMfa, ct);
            return workspace is null ? ApiErrors.Problem(403, "tenant.access_denied") : Results.Ok(workspace);
        }).RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.AssociationRead));
        app.MapGet("/api/v1/associations/{tenantId:guid}/finance-dashboard",
            async (HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Ok(await service.ReadFinanceDashboardAsync(ct));
            }).RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.FinanceDashboardRead))
            .AddEndpointFilter<AdministrationErrorFilter>();
        app.MapGet("/api/v1/associations/{tenantId:guid}/transparency/summary",
            async (HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Ok(await service.ReadTransparencyAsync(ct));
            }).RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.TransparencyRead))
            .AddEndpointFilter<AdministrationErrorFilter>();
        var documents = app.MapGroup("/api/v1/associations/{tenantId:guid}/transparency/documents")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var readDocuments = new TenantPermission(RolePermissions.TransparencyRead);
        var publishDocuments = new TenantPermission(RolePermissions.TransparencyPublish);
        documents.MapGet("", async (long? before, UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ListTransparencyDocumentsAsync(before, ct));
        }).WithMetadata(readDocuments);
        documents.MapGet("/{id:guid}/pdf", async (Guid id, UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(await service.DownloadTransparencyDocumentAsync(id, ct), "application/pdf", $"association-document-{id:N}.pdf");
        }).WithMetadata(readDocuments);
        documents.MapPost("", async (PublishTransparencyDocument request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.PublishTransparencyDocumentAsync(request, ct);
            return Results.NoContent();
        }).WithMetadata(publishDocuments, new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(7_100_000));
        documents.MapPost("/{id:guid}/withdraw", async (Guid id, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.WithdrawTransparencyDocumentAsync(id, ct);
            return Results.NoContent();
        }).WithMetadata(publishDocuments);
        var compliance = app.MapGroup("/api/v1/associations/{tenantId:guid}/compliance")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var readCompliance = new TenantPermission(RolePermissions.ComplianceRead);
        compliance.MapGet("/email-contact", async (UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var contact = await service.ReadBillingContactAsync(ct);
            return Results.Ok(new { contact.Verified, contact.Pending });
        }).WithMetadata(readCompliance);
        compliance.MapPost("/email-contact/verify", BillingEmail.RequestAsync)
            .WithMetadata(readCompliance).RequireRateLimiting("billing-email");
        compliance.MapPost("/email-contact/confirm", BillingEmail.ConfirmAsync)
            .WithMetadata(readCompliance).RequireRateLimiting("billing-email");
        compliance.MapDelete("/email-contact", async (UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.UpdateBillingContactAsync(null, ct);
            return Results.NoContent();
        }).WithMetadata(readCompliance);
        compliance.MapGet("", async (bool? remindersOnly, UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadComplianceAsync(remindersOnly ?? false, ct));
        }).WithMetadata(new TenantPermission(RolePermissions.ComplianceRead));
        compliance.MapPut("", async (SaveComplianceDeadline request, UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.SaveComplianceAsync(request, ct));
        }).WithMetadata(new TenantPermission(RolePermissions.ComplianceManage));
        var announcements = app.MapGroup("/api/v1/associations/{tenantId:guid}/announcements")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var publishAnnouncement = new TenantPermission(RolePermissions.AnnouncementsPublish);
        announcements.MapGet("", async (long? before, UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ListAnnouncementsAsync(before, ct));
        }).WithMetadata(new TenantPermission(RolePermissions.AnnouncementsRead));
        announcements.MapPost("", async (PublishAnnouncement request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.PublishAnnouncementAsync(request, ct);
            return Results.NoContent();
        }).WithMetadata(publishAnnouncement);
        announcements.MapPost("/{id:guid}/withdraw", async (Guid id, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.WithdrawAnnouncementAsync(id, ct);
            return Results.NoContent();
        }).WithMetadata(publishAnnouncement);
        announcements.MapGet("/{id:guid}/email", AnnouncementEmail.ReviewAsync).WithMetadata(publishAnnouncement);
        announcements.MapPost("/{id:guid}/email", AnnouncementEmail.SendAsync).WithMetadata(publishAnnouncement);
        announcements.MapGet("/{id:guid}/sms", AnnouncementSms.ReviewAsync).WithMetadata(publishAnnouncement);
        announcements.MapPost("/{id:guid}/sms", AnnouncementSms.SendAsync).WithMetadata(publishAnnouncement).RequireRateLimiting("sms-alerts");
        var readAnnouncements = new TenantPermission(RolePermissions.AnnouncementsRead);
        announcements.MapGet("/email-contact", async (UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var contact = await service.ReadBillingContactAsync(ct);
            return Results.Ok(new { contact.Verified, contact.Pending });
        }).WithMetadata(readAnnouncements);
        announcements.MapPost("/email-contact/verify", BillingEmail.RequestAsync)
            .WithMetadata(readAnnouncements).RequireRateLimiting("billing-email");
        announcements.MapPost("/email-contact/confirm", BillingEmail.ConfirmAsync)
            .WithMetadata(readAnnouncements).RequireRateLimiting("billing-email");
        announcements.MapDelete("/email-contact", async (UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.UpdateBillingContactAsync(null, ct);
            return Results.NoContent();
        }).WithMetadata(readAnnouncements);
    }

    private static async Task<IResult> ReadAssociationAsync(KomunidadDbContext database, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var association = await database.Associations.AsNoTracking()
            .Select(x => new { x.TenantId, x.Name, AssociationType = x.Type.ToString() })
            .SingleOrDefaultAsync(cancellationToken);
        return association is null ? ApiErrors.Problem(403, "tenant.access_denied") : Results.Ok(association);
    }
}
