using Komunidad.Api.Security;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

public static class PrivacyEndpoints
{
    public sealed record AcknowledgeRequest(string Version, string Hash);
    public sealed record VerifyMobileRequest(string? Number);
    public sealed record ConfirmMobileRequest(string? Code);

    public static void MapPrivacyEndpoints(this WebApplication app)
    {
        app.MapPost("/api/v1/associations/{tenantId:guid}/privacy-notice/acknowledge", AcknowledgeAsync)
            .RequireAuthorization()
            .WithMetadata(new TenantPermission(RolePermissions.PrivacyAcknowledge, RequiresCurrentNotice: false))
            .AddEndpointFilter<AdministrationErrorFilter>();

        var requests = app.MapGroup("/api/v1/associations/{tenantId:guid}/privacy-requests")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var self = new TenantPermission(RolePermissions.PrivacyRequestsSelf);
        var review = new TenantPermission(RolePermissions.PrivacyRequestsReview);
        var profile = app.MapGroup("/api/v1/associations/{tenantId:guid}/resident-profile")
            .RequireAuthorization().WithMetadata(self).AddEndpointFilter<AdministrationErrorFilter>();
        profile.MapGet("", async (PrivacyRequestAdministration service, IResidentSmsTransport sms, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var data = await service.ReadProfileAsync(ct);
            return Results.Ok(data with { MobileVerificationAvailable = sms.Available });
        });
        profile.MapPost("/mobile/verify", async (VerifyMobileRequest request, PrivacyRequestAdministration service,
            IResidentSmsTransport sms, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!sms.Available) { return ApiErrors.Problem(503, "resident_mobile.unavailable"); }
            var (number, code) = await service.RequestMobileVerificationAsync(request.Number, ct);
            return Results.Ok(new { submitted = await sms.SendVerificationAsync(number, code, ct) });
        }).RequireRateLimiting("resident-mobile-send");
        profile.MapPost("/mobile/confirm", async (ConfirmMobileRequest request, PrivacyRequestAdministration service, CancellationToken ct) =>
        {
            await service.ConfirmMobileAsync(request.Code, ct);
            return Results.NoContent();
        }).RequireRateLimiting("resident-mobile-confirm");
        profile.MapDelete("/mobile", async (PrivacyRequestAdministration service, CancellationToken ct) =>
        {
            await service.RemoveMobileAsync(ct);
            return Results.NoContent();
        });
        profile.MapPut("/mobile/statement-sms", async (SaveStatementSmsConsent request, PrivacyRequestAdministration service, CancellationToken ct) =>
        {
            await service.SetStatementSmsConsentAsync(request, ct);
            return Results.NoContent();
        });
        profile.MapPut("/consent", async (SaveResidentConsent request, PrivacyRequestAdministration service, CancellationToken ct) =>
        {
            await service.SaveConsentAsync(request, ct);
            return Results.NoContent();
        });
        requests.MapGet("", async (long? before, PrivacyRequestAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ListAsync(review: false, openOnly: false, before, ct));
        }).WithMetadata(self);
        requests.MapPost("", async (SubmitPrivacyRequest request, PrivacyRequestAdministration service, CancellationToken ct) =>
        {
            await service.SubmitAsync(request, ct);
            return Results.NoContent();
        }).WithMetadata(self);
        requests.MapPost("/{id:guid}/export", async (Guid id, PrivacyRequestAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            var file = await service.DownloadExportAsync(id, ct);
            return Results.File(file, "application/json", "komunidad-personal-data.json");
        }).WithMetadata(self).RequireRateLimiting("privacy-export");
        requests.MapGet("/review", async (bool? openOnly, long? before, PrivacyRequestAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ListAsync(review: true, openOnly ?? true, before, ct));
        }).WithMetadata(review);
        requests.MapPost("/review/{id:guid}/close", PrivacyRequestEmail.CloseAsync).WithMetadata(review);
        requests.MapPost("/review/{id:guid}/email", PrivacyRequestEmail.NotifyAsync).WithMetadata(review);
        requests.MapGet("/email-contact", async (UnitAccessAdministration service, CancellationToken ct) =>
        {
            var contact = await service.ReadBillingContactAsync(ct);
            return Results.Ok(new { contact.Verified, contact.Pending });
        }).WithMetadata(self);
        requests.MapPost("/email-contact/verify", BillingEmail.RequestAsync).WithMetadata(self).RequireRateLimiting("billing-email");
        requests.MapPost("/email-contact/confirm", BillingEmail.ConfirmAsync).WithMetadata(self).RequireRateLimiting("billing-email");
        requests.MapDelete("/email-contact", async (UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.UpdateBillingContactAsync(null, ct);
            return Results.NoContent();
        }).WithMetadata(self);
    }

    private static async Task<IResult> AcknowledgeAsync(AcknowledgeRequest request, AdministrationActor actor,
        IPrivacyNoticeProvider notices, PrivacyAcknowledgments acknowledgments, CancellationToken cancellationToken)
    {
        var notice = notices.GetCurrent();
        if (request.Version != notice.Version || request.Hash != notice.Hash)
        {
            return ApiErrors.Problem(409, "privacy.notice_changed");
        }
        await acknowledgments.RecordAsync(actor.UserId!.Value, actor.CompletedMfa, notice, cancellationToken);
        return Results.NoContent();
    }
}
