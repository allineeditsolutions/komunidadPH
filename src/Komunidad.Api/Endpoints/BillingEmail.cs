using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;

namespace Komunidad.Api.Endpoints;

internal sealed record BillingEmailRequest(string Email);
internal sealed record BillingEmailCode(string Code);

internal static class BillingEmail
{
    internal static async Task<IResult> RequestAsync(BillingEmailRequest request, HttpContext context,
        IConfiguration configuration, AssociationHosts hosts, IDataProtectionProvider protection,
        UnitAccessAdministration service, IInvitationMailTransport transport, CancellationToken ct)
    {
        if (!InvitationEmail.TryAddress(request.Email, out var recipient))
        {
            return ApiErrors.Problem(400, "billing_contact.invalid_email");
        }
        if (!InvitationEmail.TryRelay(configuration, context, hosts, out _, out var from))
        {
            return ApiErrors.Problem(503, "billing_contact.email_unavailable");
        }
        var protector = Protector(protection, context);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await service.SaveBillingChallengeAsync(protector.Protect(recipient!.Address),
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code))), ct);
        using var message = new MailMessage(from!, recipient)
        {
            Subject = "Verify your KomunidadPH email",
            Body = $"Enter this code in your signed-in KomunidadPH workspace within 15 minutes.\n\n{code}"
        };
        return Results.Ok(new { submitted = await InvitationEmail.TrySendAsync(transport, message, ct) });
    }

    internal static async Task<IResult> ConfirmAsync(BillingEmailCode request, UnitAccessAdministration service, CancellationToken ct)
    {
        var code = request.Code?.Trim().ToUpperInvariant();
        if (code is not { Length: 32 } || !code.All(char.IsAsciiHexDigit))
        {
            return ApiErrors.Problem(400, "billing_contact.invalid_code");
        }
        await service.UpdateBillingContactAsync(SHA256.HashData(Encoding.UTF8.GetBytes(code)), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> SendDecisionAsync(Guid id, HttpContext context, IConfiguration configuration,
        AssociationHosts hosts, IDataProtectionProvider protection, UnitAccessAdministration service,
        IInvitationMailTransport transport, CancellationToken ct)
    {
        if (!InvitationEmail.TryRelay(configuration, context, hosts, out var origin, out var from))
        {
            return ApiErrors.Problem(503, "billing_contact.email_unavailable");
        }
        var claim = await service.ClaimDepositEmailAsync(id, ct);
        if (claim.EncryptedEmail is null) { return Results.Ok(new { status = claim.Status }); }
        var submitted = await SendNoticeAsync(Protector(protection, context), claim.EncryptedEmail, from!,
            "A KomunidadPH deposit decision is available",
            $"Sign in to KomunidadPH to review your bank deposit status under Statement.\n\n{new Uri(origin!, "/onboarding/")}", transport, ct);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.CompleteDepositEmailAsync(id, submitted, deadline.Token);
        return Results.Ok(new { status = submitted ? "Submitted" : "Unconfirmed" });
    }

    internal static async Task<IResult> SendStatementsAsync(Guid id, HttpContext context, IConfiguration configuration,
        AssociationHosts hosts, IDataProtectionProvider protection, BillingRateAdministration service,
        IInvitationMailTransport transport, CancellationToken ct)
    {
        if (!InvitationEmail.TryRelay(configuration, context, hosts, out var origin, out var from))
        {
            return ApiErrors.Problem(503, "billing_contact.email_unavailable");
        }
        var batch = await service.ClaimStatementEmailsAsync(id, ct);
        var tenantId = context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value;
        var link = new UriBuilder(new Uri(origin!, "/onboarding/")) { Query = $"association={tenantId:D}" }.Uri;
        var protector = Protector(protection, context);
        var outcomes = await Task.WhenAll(batch.Recipients.Select(async recipient =>
        {
            var submitted = await SendNoticeAsync(protector, recipient.EncryptedEmail, from!,
                "A KomunidadPH statement is available",
                $"Sign in to KomunidadPH and open Statement → Delivered statements to view your monthly statement.\n\n{link}",
                transport, ct);
            return new KeyValuePair<Guid, bool>(recipient.UserId, submitted);
        }));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.CompleteStatementEmailsAsync(id, outcomes.ToDictionary(), deadline.Token);
        return Results.Ok(new StatementEmailReceipt(outcomes.Count(x => x.Value), outcomes.Count(x => !x.Value),
            batch.PreviouslyAttempted, batch.AwaitingVerifiedEmail, batch.Remaining));
    }

    internal static async Task<bool> SendNoticeAsync(IDataProtector protector, string encryptedEmail, MailAddress from,
        string subject, string body, IInvitationMailTransport transport, CancellationToken ct)
    {
        try
        {
            var address = protector.Unprotect(encryptedEmail);
            using var message = new MailMessage(from, new MailAddress(address))
            {
                Subject = subject,
                Body = body
            };
            return await InvitationEmail.TrySendAsync(transport, message, ct);
        }
        catch (CryptographicException) { return false; }
    }

    private static IDataProtector Protector(IDataProtectionProvider protection, HttpContext context)
        => ContactProtector(protection, context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value);

    internal static IDataProtector ContactProtector(IDataProtectionProvider protection, Guid tenant)
        => BillingContactProtection.CreateProtector(protection, tenant);
}
