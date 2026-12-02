using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class VendorEndpoints
{
    internal static void MapVendorEndpoints(this WebApplication app)
    {
        var vendors = app.MapGroup("/api/v1/associations/{tenantId:guid}/vendors")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var manage = new TenantPermission(RolePermissions.MaintenanceReview);
        var requestLimit = new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(16_384);
        vendors.MapGet("", async (long? before, VendorAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(before, ct))).WithMetadata(new TenantPermission(RolePermissions.VendorsRead));
        vendors.MapPost("", async (SaveVendorRequest request, VendorAdministration service, CancellationToken ct) =>
        {
            await service.SaveAsync(request, true, ct);
            return Results.NoContent();
        }).WithMetadata(manage, requestLimit);
        vendors.MapPut("/{id:guid}", async (Guid id, SaveVendorRequest request, VendorAdministration service, CancellationToken ct) =>
        {
            await service.SaveAsync(request with { Id = id }, false, ct);
            return Results.NoContent();
        }).WithMetadata(manage, requestLimit);
    }
}
