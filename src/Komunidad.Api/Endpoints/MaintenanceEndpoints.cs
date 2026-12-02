using System.Text.Json;
using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class MaintenanceEndpoints
{
    private const int MaxRequestBytes = (MaintenanceRequest.MaxPhotoBytes + 2) / 3 * 4 + 8192;

    internal static void MapMaintenanceEndpoints(this WebApplication app)
    {
        var requests = app.MapGroup("/api/v1/associations/{tenantId:guid}/maintenance")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var self = new TenantPermission(RolePermissions.MaintenanceSelf);
        var review = new TenantPermission(RolePermissions.MaintenanceReview);
        requests.MapGet("", async (long? before, MaintenanceAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(false, false, before, ct))).WithMetadata(self);
        requests.MapPost("", SubmitAsync).WithMetadata(self);
        requests.MapGet("/{id:guid}/photo", (Guid id, HttpContext context, MaintenanceAdministration service, CancellationToken ct) =>
            DownloadAsync(id, false, context, service, ct)).WithMetadata(self);
        requests.MapGet("/review", async (bool? openOnly, long? before, MaintenanceAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(true, openOnly ?? true, before, ct))).WithMetadata(review);
        requests.MapGet("/review/{id:guid}/photo", (Guid id, HttpContext context, MaintenanceAdministration service, CancellationToken ct) =>
            DownloadAsync(id, true, context, service, ct)).WithMetadata(review);
        requests.MapPost("/review/{id:guid}", async (Guid id, UpdateMaintenanceRequest request, MaintenanceAdministration service,
            CancellationToken ct) =>
        {
            await service.UpdateAsync(id, request, ct);
            return Results.NoContent();
        }).WithMetadata(review);
    }

    private static async Task<IResult> SubmitAsync(HttpRequest request, MaintenanceAdministration service, CancellationToken ct)
    {
        if (!request.HasJsonContentType()) { return ApiErrors.Problem(415, "maintenance.invalid"); }
        if (request.ContentLength > MaxRequestBytes) { return ApiErrors.Problem(413, "maintenance.invalid_photo"); }
        var buffer = new byte[request.ContentLength is >= 0 ? (int)request.ContentLength.Value + 1 : MaxRequestBytes + 1];
        var count = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        if (count > MaxRequestBytes) { return ApiErrors.Problem(413, "maintenance.invalid_photo"); }
        SubmitMaintenanceRequest? submission;
        try { submission = JsonSerializer.Deserialize<SubmitMaintenanceRequest>(buffer.AsSpan(0, count), JsonSerializerOptions.Web); }
        catch (JsonException) { return ApiErrors.Problem(400, "maintenance.invalid"); }
        if (submission is null) { return ApiErrors.Problem(400, "maintenance.invalid"); }
        await service.SubmitAsync(submission, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DownloadAsync(Guid id, bool review, HttpContext context,
        MaintenanceAdministration service, CancellationToken ct)
    {
        var photo = await service.ReadPhotoAsync(id, review, ct);
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(photo.Content, photo.ContentType, photo.ContentType == "image/png" ? "maintenance-photo.png" : "maintenance-photo.jpg");
    }
}
