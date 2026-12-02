using Komunidad.Api.Security;
using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

public static class MembershipEndpoints
{
    public static void MapMembershipEndpoints(this WebApplication app)
    {
        var administration = app.MapGroup("/api/v1/associations/{tenantId:guid}")
            .RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.UsersManage))
            .AddEndpointFilter<AdministrationErrorFilter>();
        administration.MapPost("/invitations", async (CreateInvitationRequest request, IInvitationService service, CancellationToken cancellationToken) =>
            Results.Json(await service.CreateAsync(request, cancellationToken), statusCode: 201));
        administration.MapPost("/invitations/email", InvitationEmail.IssueAsync).RequireRateLimiting("invitation-email");
        administration.MapGet("/invitations", async (long? after, int? limit, IInvitationService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.ListAsync(after ?? 0, limit ?? 50, cancellationToken)));
        administration.MapPost("/invitations/{invitationId:guid}/revoke", async (Guid invitationId, IInvitationService service, CancellationToken cancellationToken) =>
        {
            await service.RevokeAsync(invitationId, cancellationToken);
            return Results.NoContent();
        });
        administration.MapGet("/memberships", async (long? after, int? limit, IMembershipAdministration service, CancellationToken cancellationToken) =>
            Results.Ok(await service.ListAsync(after ?? 0, limit ?? 50, cancellationToken)));
        administration.MapGet("/officer-turnovers", async (long? after, int? limit, OfficerTurnoverService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.ListAsync(after ?? 0, limit ?? 50, cancellationToken)));
        administration.MapPost("/officer-turnovers/preview", async (TurnoverRequest request, OfficerTurnoverService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.PreviewAsync(request, cancellationToken)));
        administration.MapPost("/officer-turnovers", async (TurnoverRequest request, OfficerTurnoverService service, CancellationToken cancellationToken) =>
            Results.Json(await service.ScheduleAsync(request, cancellationToken), statusCode: 201));
        administration.MapPost("/officer-turnovers/{id:guid}/cancel", async (Guid id, OfficerTurnoverService service, CancellationToken cancellationToken) =>
        {
            await service.CancelAsync(id, cancellationToken);
            return Results.NoContent();
        });
        administration.MapPost("/memberships/{userId:guid}/{role}/revoke",
            async (Guid userId, string role, RevokeMembershipRequest request, IMembershipAdministration service, CancellationToken cancellationToken) =>
            {
                await service.RevokeAsync(userId, role, request.Reason, cancellationToken);
                return Results.NoContent();
            });

        var enrollment = app.MapGroup("/api/v1").AddEndpointFilter<AdministrationErrorFilter>();
        enrollment.MapGet("/privacy-notice", (IPrivacyNoticeProvider provider) => Results.Ok(provider.GetCurrent())).AllowAnonymous();
        enrollment.MapPost("/invitations/accept", async (AcceptInvitationRequest request, bool? details, HttpContext context,
            AssociationHosts hosts, IInvitationService service, CancellationToken cancellationToken) =>
        {
            if (hosts.Find(context.Request.Host.Host) is { } boundTenant && request.TenantId != boundTenant)
            {
                throw new AdministrationException("invitation.invalid");
            }
            var requiresMfa = await service.AcceptAsync(request, cancellationToken);
            return details == true ? Results.Ok(new { requiresMfa }) : Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("auth");
    }
}
