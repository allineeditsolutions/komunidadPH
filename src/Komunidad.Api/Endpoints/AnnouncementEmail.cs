using Komunidad.Api.Security;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;

namespace Komunidad.Api.Endpoints;

internal static class AnnouncementEmail
{
    internal static async Task<IResult> ReviewAsync(Guid id, HttpContext context, UnitAccessAdministration service, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var batch = await service.PrepareAnnouncementEmailAsync(id, false, ct);
        return Results.Ok(batch.Receipt);
    }

    internal static async Task<IResult> SendAsync(Guid id, HttpContext context, IConfiguration configuration,
        AssociationHosts hosts, IDataProtectionProvider protection, UnitAccessAdministration service,
        IInvitationMailTransport transport, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!InvitationEmail.TryRelay(configuration, context, hosts, out var origin, out var from))
        {
            return ApiErrors.Problem(503, "announcement.email_unavailable");
        }

        var batch = await service.PrepareAnnouncementEmailAsync(id, true, ct);
        var tenant = context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value;
        var link = new UriBuilder(new Uri(origin!, "/onboarding/")) { Query = $"association={tenant:D}" }.Uri;
        var protector = BillingEmail.ContactProtector(protection, tenant);
        var subject = batch.Emergency ? "Emergency notice from your KomunidadPH association" : "New announcement in KomunidadPH";
        var description = batch.Emergency ? "an emergency notice" : "a new announcement";
        var outcomes = await Task.WhenAll(batch.Recipients.Select(async recipient => new KeyValuePair<Guid, bool>(recipient.UserId,
            await BillingEmail.SendNoticeAsync(protector, recipient.EncryptedEmail, from!, subject,
                $"Sign in to KomunidadPH and open Announcements to read {description} from your association.\n\n{link}", transport, ct))));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.CompleteAnnouncementEmailAsync(id, outcomes.ToDictionary(), deadline.Token);
        var submitted = outcomes.Count(outcome => outcome.Value);
        return Results.Ok(batch.Receipt with { Submitted = batch.Receipt.Submitted + submitted,
            Unconfirmed = batch.Receipt.Unconfirmed + outcomes.Length - submitted });
    }
}
