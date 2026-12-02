using Komunidad.Api.Security;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;

namespace Komunidad.Api.Endpoints;

internal static class AnnouncementSms
{
    internal static async Task<IResult> ReviewAsync(Guid id, HttpContext context, UnitAccessAdministration service,
        IResidentSmsTransport transport, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var batch = await service.PrepareAnnouncementSmsAsync(id, false, ct);
        return Results.Ok(batch.Receipt with { GatewayAvailable = transport.Available });
    }

    internal static async Task<IResult> SendAsync(Guid id, HttpContext context, IDataProtectionProvider protection,
        UnitAccessAdministration service, IResidentSmsTransport transport, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!transport.Available) { return ApiErrors.Problem(503, "announcement.sms_unavailable"); }
        var batch = await service.PrepareAnnouncementSmsAsync(id, true, ct);
        var current = await service.RecheckAnnouncementSmsAsync(id, batch.Recipients.Select(row => row.UserId).ToArray(), ct);
        var tenant = context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value;
        var message = batch.Emergency
            ? "Emergency notice in KomunidadPH. Sign in and open Announcements to read the update."
            : "New announcement in KomunidadPH. Sign in and open Announcements to read the update.";
        var outcomes = await SmsAlertDelivery.DispatchAsync(batch.Recipients, current, tenant, protection, transport, message, ct);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.CompleteAnnouncementSmsAsync(id, outcomes.ToDictionary(), deadline.Token);
        return Results.Ok(batch.Receipt with
        {
            Submitted = batch.Receipt.Submitted + outcomes.Count(row => row.Value == true),
            Unconfirmed = batch.Receipt.Unconfirmed + outcomes.Count(row => row.Value == false),
            Skipped = batch.Receipt.Skipped + outcomes.Count(row => row.Value == null),
        });
    }
}
