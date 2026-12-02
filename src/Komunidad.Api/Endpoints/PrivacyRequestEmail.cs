using Komunidad.Api.Security;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komunidad.Api.Endpoints;

internal static class PrivacyRequestEmail
{
    internal static async Task<IResult> CloseAsync(Guid id, ClosePrivacyRequest request, HttpContext context, IConfiguration configuration,
        AssociationHosts hosts, IDataProtectionProvider protection, PrivacyRequestAdministration service,
        IInvitationMailTransport transport, ILogger<PrivacyRequestAdministration> logger, CancellationToken ct)
    {
        if (await service.CloseAsync(id, request, ct))
        {
            try { await SendAsync(id, context, configuration, hosts, protection, service, transport, ct); }
            catch (Exception error) when (error is AdministrationException or DbUpdateException or NpgsqlException or OperationCanceledException or FormatException)
            {
                logger.LogWarning("A privacy notification could not be completed after closure.");
            }
        }
        return Results.NoContent();
    }

    internal static async Task<IResult> NotifyAsync(Guid id, HttpContext context, IConfiguration configuration, AssociationHosts hosts,
        IDataProtectionProvider protection, PrivacyRequestAdministration service, IInvitationMailTransport transport, CancellationToken ct)
        => Results.Ok(new { status = await SendAsync(id, context, configuration, hosts, protection, service, transport, ct) });

    private static async Task<string> SendAsync(Guid id, HttpContext context, IConfiguration configuration, AssociationHosts hosts,
        IDataProtectionProvider protection, PrivacyRequestAdministration service, IInvitationMailTransport transport, CancellationToken ct)
    {
        if (!InvitationEmail.TryRelay(configuration, context, hosts, out var origin, out var from)) { return "Unavailable"; }
        var claim = await service.ClaimPrivacyEmailAsync(id, ct);
        if (claim.ProtectedEmail is null) { return claim.Status; }
        var tenant = context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value;
        var link = new UriBuilder(new Uri(origin!, "/onboarding/")) { Query = $"association={tenant:D}" }.Uri;
        var submitted = await BillingEmail.SendNoticeAsync(BillingEmail.ContactProtector(protection, tenant), claim.ProtectedEmail, from!,
            "You have a KomunidadPH update", $"Sign in to KomunidadPH to view your latest update.\n\n{link}", transport, ct);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.CompletePrivacyEmailAsync(id, submitted, deadline.Token);
        return submitted ? "Submitted" : "Unconfirmed";
    }
}
