using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

public static class BillingEndpoints
{
    public static void MapBillingEndpoints(this WebApplication app)
    {
        var billing = app.MapGroup("/api/v1/associations/{tenantId:guid}/billing")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var read = new TenantPermission(RolePermissions.BillingRatesRead);
        var propose = new TenantPermission(RolePermissions.BillingRatesPropose);
        var approve = new TenantPermission(RolePermissions.SettingsApprove);
        var postRun = new TenantPermission(RolePermissions.BillingRunsPost);

        billing.MapGet("/penalties/review", async (UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReviewPenaltyRunAsync(ct))).WithMetadata(postRun);
        billing.MapPost("/penalties", async (PostPenaltyRunRequest request, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.PostPenaltyRunAsync(request, ct))).WithMetadata(postRun);

        billing.MapGet("/rates", async (long? before, int? limit, bool? pendingOnly, BillingRateAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(before ?? 0, limit ?? 50, pendingOnly ?? false, ct))).WithMetadata(read);
        billing.MapPost("/rates", async (ProposeBillingRateRequest request, BillingRateAdministration service, CancellationToken ct) =>
            Results.Json(await service.ProposeAsync(request, ct), statusCode: 201)).WithMetadata(propose);
        billing.MapPost("/rates/{id:guid}/approve", async (Guid id, HttpRequest request, BillingRateAdministration service, CancellationToken ct) =>
            Results.Ok(await service.DecideAsync(id, await SettingsEndpoints.ReadResolutionUploadAsync(request, ct), ct))).WithMetadata(approve);
        billing.MapPost("/rates/{id:guid}/decline", async (Guid id, BillingRateAdministration service, CancellationToken ct) =>
            Results.Ok(await service.DecideAsync(id, null, ct))).WithMetadata(approve);
        billing.MapGet("/rates/{id:guid}/resolution", async (Guid id, HttpContext context, BillingRateAdministration service, CancellationToken ct) =>
        {
            var content = await service.ReadResolutionAsync(id, ct);
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(content, "application/pdf", "board-resolution.pdf");
        }).WithMetadata(read);
        billing.MapGet("/preview", async (DateOnly asOf, long? after, int? limit, BillingRateAdministration service, CancellationToken ct) =>
            Results.Ok(await service.PreviewAsync(asOf, after ?? 0, limit ?? 25, ct))).WithMetadata(read);
        billing.MapGet("/runs/review", async (DateOnly dueOn, BillingRateAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReviewRunAsync(dueOn, ct))).WithMetadata(read);
        billing.MapPost("/runs", async (PostBillingRunRequest request, BillingRateAdministration service, CancellationToken ct) =>
            Results.Ok(await service.PostRunAsync(request, ct))).WithMetadata(new TenantPermission(RolePermissions.BillingRunsPost));
        billing.MapPost("/runs/{id:guid}/deliver-statements", async (Guid id, BillingRateAdministration service, CancellationToken ct) =>
            Results.Ok(await service.DeliverStatementsAsync(id, ct))).WithMetadata(new TenantPermission(RolePermissions.BillingRunsPost));
        billing.MapPost("/runs/{id:guid}/email-statements", BillingEmail.SendStatementsAsync)
            .WithMetadata(new TenantPermission(RolePermissions.BillingRunsPost)).RequireRateLimiting("billing-email");
        billing.MapPost("/runs/{id:guid}/sms-statements", StatementSms.SendAsync)
            .WithMetadata(postRun).RequireRateLimiting("sms-alerts");
    }
}
