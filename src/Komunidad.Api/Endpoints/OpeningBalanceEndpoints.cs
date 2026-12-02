using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

public static class OpeningBalanceEndpoints
{
    public static void MapOpeningBalanceEndpoints(this WebApplication app)
    {
        var association = app.MapGroup("/api/v1/associations/{tenantId:guid}")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var read = new TenantPermission(RolePermissions.OpeningBalancesRead);
        var signOff = new TenantPermission(RolePermissions.OpeningBalancesSignOff);
        association.MapPost("/imports", (DateOnly asOf, HttpRequest request, OpeningBalanceAdministration service, CancellationToken ct) =>
            WorkbookUpload.ReadAsync(request, async bytes => Results.Ok(await service.ImportAsync(bytes, asOf, ct)), ct))
            .WithMetadata(read);
        association.MapGet("/opening-balances", async (long? after, int? limit, bool? pendingOnly,
            OpeningBalanceAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(after ?? 0, limit ?? 50, pendingOnly ?? false, ct))).WithMetadata(read);
        association.MapPost("/opening-balances/{id:guid}/sign-off", async (Guid id, OpeningBalanceDecision request,
            OpeningBalanceAdministration service, CancellationToken ct) =>
            Results.Ok(await service.DecideAsync(id, request, ct))).WithMetadata(signOff);
    }
}
