using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class BudgetEndpoints
{
    internal static void MapBudgetEndpoints(this WebApplication app)
    {
        var budgets = app.MapGroup("/api/v1/associations/{tenantId:guid}/budgets")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var read = new TenantPermission(RolePermissions.BudgetsRead);
        var decide = new TenantPermission(RolePermissions.BudgetsDecide);
        budgets.MapGet("", async (int? year, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadBudgetAsync(year, ct))).WithMetadata(read);
        budgets.MapPost("", async (ProposeBudgetRequest request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.ProposeBudgetAsync(request, ct);
            return Results.NoContent();
        }).WithMetadata(new TenantPermission(RolePermissions.BudgetsPropose));
        budgets.MapPost("/{id:guid}/approve", async (Guid id, HttpRequest request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.DecideBudgetAsync(id, await SettingsEndpoints.ReadResolutionUploadAsync(request, ct), null, ct);
            return Results.NoContent();
        }).WithMetadata(decide);
        budgets.MapPost("/{id:guid}/decline", async (Guid id, DeclineBudgetRequest request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.DecideBudgetAsync(id, null, request.Reason, ct);
            return Results.NoContent();
        }).WithMetadata(decide);
        budgets.MapGet("/{id:guid}/resolution", async (Guid id, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var pdf = await service.ReadBudgetResolutionAsync(id, ct);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(pdf, "application/pdf", "budget-resolution.pdf");
        }).WithMetadata(read);
    }
}
