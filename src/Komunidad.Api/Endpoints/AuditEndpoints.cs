using Komunidad.Api.Security;
using Komunidad.Application.Audit;
using Komunidad.Domain.Identity;

namespace Komunidad.Api.Endpoints;

public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/associations/{tenantId:guid}/audit-events",
            async (long? after, int? limit, long? through, IAuditReader reader, CancellationToken cancellationToken) =>
            {
                var cursor = after ?? 0;
                var pageSize = limit ?? 50;
                if (cursor < 0 || pageSize is < 1 or > 100 || through < cursor)
                {
                    return ApiErrors.Problem(400, "audit.invalid_cursor");
                }
                return Results.Ok(await reader.ReadAsync(cursor, pageSize, cancellationToken, through));
            }).RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.AuditRead));
    }
}
