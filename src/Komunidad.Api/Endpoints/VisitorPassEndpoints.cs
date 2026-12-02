using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class VisitorPassEndpoints
{
    internal static void MapVisitorPassEndpoints(this WebApplication app)
    {
        var passes = app.MapGroup("/api/v1/associations/{tenantId:guid}/visitor-passes")
            .RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.VisitorPassesSelf))
            .AddEndpointFilter<AdministrationErrorFilter>();
        passes.MapGet("", async (long? before, VisitorPassAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(before, ct)));
        passes.MapPost("", async (CreateVisitorPass request, VisitorPassAdministration service, CancellationToken ct) =>
            Results.Ok(await service.CreateAsync(request, ct)));
        passes.MapPost("/{id:guid}/revoke", async (Guid id, VisitorPassAdministration service, CancellationToken ct) =>
        {
            await service.RevokeAsync(id, ct);
            return Results.NoContent();
        });

        var gate = app.MapGroup("/api/v1/associations/{tenantId:guid}/gate")
            .RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.GateOperate))
            .AddEndpointFilter<AdministrationErrorFilter>();
        gate.MapPost("/validate", async (CheckGatePass request, VisitorPassAdministration service, CancellationToken ct) =>
            Results.Ok(await service.CheckGatePassAsync(request.Credential, ct))).RequireRateLimiting("gate-pass");
        gate.MapPost("/entries", async (RecordGateEntry request, VisitorPassAdministration service, CancellationToken ct) =>
            Results.Ok(await service.RecordGateEntryAsync(request, ct))).RequireRateLimiting("gate-pass");
        gate.MapGet("/entries", async (long? before, VisitorPassAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListGateVisitsAsync(GateVisitView.Entries, before, ct)));
        gate.MapGet("/inside", async (long? before, VisitorPassAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListGateVisitsAsync(GateVisitView.Inside, before, ct)));
        gate.MapGet("/exits", async (long? before, VisitorPassAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListGateVisitsAsync(GateVisitView.Exits, before, ct)));
        gate.MapPost("/entries/{passId:guid}/exit", async (Guid passId, RecordGateExit request, VisitorPassAdministration service,
            CancellationToken ct) => Results.Ok(await service.RecordGateExitAsync(passId, request, ct)));
    }
}
