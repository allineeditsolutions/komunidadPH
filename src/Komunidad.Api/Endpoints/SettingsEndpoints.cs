using Komunidad.Api.Security;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;
using Komunidad.Infrastructure.Persistence;

namespace Komunidad.Api.Endpoints;

public static class SettingsEndpoints
{
    public static void MapSettingsEndpoints(this WebApplication app)
    {
        var settings = app.MapGroup("/api/v1/associations/{tenantId:guid}/settings")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var read = new TenantPermission(RolePermissions.SettingsRead);
        var manage = new TenantPermission(RolePermissions.SettingsManage);
        var approve = new TenantPermission(RolePermissions.SettingsApprove);
        settings.MapGet("", async (DateTimeOffset? asOf, SettingsAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadAsync(asOf, ct))).WithMetadata(read);
        settings.MapGet("/gate-retention-preview", async (int days, KomunidadDbContext database, CancellationToken ct) =>
        {
            if (days is < 1 or > 3650) { throw new AdministrationException("settings.invalid_value"); }
            return Results.Ok(await new GateRetention(database).PreviewAsync(days, ct));
        }).WithMetadata(read);
        settings.MapGet("/history", async (long? before, int? limit, bool? pendingOnly, SettingsAdministration service,
            CancellationToken ct) => Results.Ok(await service.HistoryAsync(before ?? 0, limit ?? 50, pendingOnly ?? false, ct)))
            .WithMetadata(read);
        settings.MapPut("/{key}", async (string key, ChangeSettingRequest request, SettingsAdministration service,
            CancellationToken ct) => Results.Json(await service.ProposeAsync(key, request, ct), statusCode: 201)).WithMetadata(manage);
        settings.MapPost("/versions/{id:guid}/decision", async (Guid id, DecideSettingRequest request,
            SettingsAdministration service, CancellationToken ct) => Results.Ok(await service.DecideAsync(id, request, ct)))
            .WithMetadata(approve);
        settings.MapPost("/versions/{id:guid}/approval-with-resolution", async (Guid id, HttpRequest request,
            SettingsAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ApproveWithResolutionAsync(id, await ReadResolutionUploadAsync(request, ct), ct)))
            .WithMetadata(approve);
        settings.MapGet("/versions/{id:guid}/resolution", async (Guid id, HttpContext context,
            SettingsAdministration service, CancellationToken ct) =>
        {
            var content = await service.ReadResolutionAsync(id, ct);
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(content, "application/pdf", "board-resolution.pdf");
        }).WithMetadata(read);
        settings.MapPost("/snapshots", async (SettingsAdministration service, CancellationToken ct) =>
            Results.Json(await service.SnapshotAsync(ct), statusCode: 201)).WithMetadata(manage);
        settings.MapGet("/snapshots/{id:guid}", async (Guid id, SettingsAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadSnapshotAsync(id, ct))).WithMetadata(read);
        settings.MapPost("/templates/preview", async (SettingsTemplateSource request, HttpContext context,
            AssociationHosts hosts, IConfiguration configuration, IPrivacyNoticeProvider notices,
            SettingsAdministration service, CancellationToken ct) =>
        {
            var notice = GetTemplateSourceNotice(request.SourceAssociationId, context, hosts, configuration, notices);
            return Results.Ok(await service.PreviewTemplateAsync(request, notice, ct));
        }).WithMetadata(manage);
        settings.MapPost("/templates/copy", async (CopySettingsTemplateRequest request, HttpContext context,
            AssociationHosts hosts, IConfiguration configuration, IPrivacyNoticeProvider notices,
            SettingsAdministration service, CancellationToken ct) =>
        {
            var notice = GetTemplateSourceNotice(request.SourceAssociationId, context, hosts, configuration, notices);
            return Results.Json(await service.CopyTemplateAsync(request, notice, ct), statusCode: 201);
        }).WithMetadata(manage);

        var roles = app.MapGroup("/api/v1/associations/{tenantId:guid}/role-permissions")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        roles.MapGet("", async (DateTimeOffset? asOf, SettingsAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadRolePermissionsAsync(asOf, ct))).WithMetadata(read);
        roles.MapPut("", async (ChangeRolePermissionRequest request, SettingsAdministration service, CancellationToken ct) =>
            Results.Json(await service.ProposeRolePermissionAsync(request, ct), statusCode: 201)).WithMetadata(manage);
    }

    internal static async Task<byte[]> ReadResolutionUploadAsync(HttpRequest request, CancellationToken ct)
    {
        if (!string.Equals(request.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            throw new AdministrationException("settings.resolution_invalid");
        }
        if (request.ContentLength > SettingResolution.MaxBytes)
        {
            throw new AdministrationException("settings.resolution_too_large");
        }

        using var content = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await request.Body.ReadAsync(buffer.AsMemory(0,
                (int)Math.Min(buffer.Length, SettingResolution.MaxBytes - content.Length + 1)), ct);
            if (read == 0) { return content.ToArray(); }
            if (content.Length + read > SettingResolution.MaxBytes)
            {
                throw new AdministrationException("settings.resolution_too_large");
            }
            content.Write(buffer, 0, read);
        }
    }

    private static PrivacyNotice? GetTemplateSourceNotice(Guid? source, HttpContext context, AssociationHosts hosts,
        IConfiguration configuration, IPrivacyNoticeProvider notices)
    {
        if (source is null) { return null; }
        if (hosts.Find(context.Request.Host.Host) is not null)
        {
            throw new AdministrationException("settings.template_shared_host_required", AdministrationError.Forbidden);
        }
        return configuration.GetValue<bool>("Privacy:RequireAcknowledgment") ? notices.GetCurrent() : null;
    }
}
