using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;

namespace Komunidad.Api.Endpoints;

internal static class StatementSms
{
    private const string Message = "Your KomunidadPH statement is ready. Sign in and open Statement > Delivered statements.";

    internal static async Task<IResult> SendAsync(Guid id, HttpContext context, IDataProtectionProvider protection,
        BillingRateAdministration service, IResidentSmsTransport transport, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!transport.Available) { return ApiErrors.Problem(503, "statement_sms.unavailable"); }
        var batch = await service.ClaimStatementSmsAsync(id, ct);
        var current = await service.RecheckStatementSmsAsync(id, batch.Recipients.Select(row => row.UserId).ToArray(), ct);
        var tenant = context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value;
        var outcomes = await SmsAlertDelivery.DispatchAsync(batch.Recipients, current, tenant, protection, transport, Message, ct);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.CompleteStatementSmsAsync(id, outcomes.ToDictionary(), deadline.Token);
        return Results.Ok(new StatementSmsReceipt(outcomes.Count(row => row.Value == true), outcomes.Count(row => row.Value == false),
            outcomes.Count(row => row.Value == null), batch.PreviouslyAttempted, batch.Remaining));
    }
}
