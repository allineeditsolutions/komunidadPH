using System.Globalization;
using System.Net;
using System.Net.Mail;
using Komunidad.Api.Security;
using Komunidad.Application.Identity;

namespace Komunidad.Api.Endpoints;

internal sealed record EmailInvitationRequest(string Email, CreateInvitationRequest Invitation);

public interface IInvitationMailTransport
{
    Task SendAsync(MailMessage message, CancellationToken cancellationToken);
}

internal sealed class SmtpInvitationMailTransport(IConfiguration configuration) : IInvitationMailTransport
{
    public async Task SendAsync(MailMessage message, CancellationToken cancellationToken)
    {
        var settings = configuration.GetSection("InvitationEmail");
        using var client = new SmtpClient(settings["Host"]!, settings.GetValue("Port", 587))
        {
            EnableSsl = true,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false
        };
        if (settings["Username"] is { Length: > 0 } username)
        {
            client.Credentials = new NetworkCredential(username, settings["Password"]);
        }
        await client.SendMailAsync(message, cancellationToken);
    }
}

internal static class InvitationEmail
{
    internal static async Task<IResult> IssueAsync(EmailInvitationRequest request, IConfiguration configuration,
        HttpContext context, AssociationHosts hosts, IInvitationService invitations, IInvitationMailTransport transport,
        CancellationToken cancellationToken)
    {
        if (request.Invitation is null || !TryAddress(request.Email, out var recipient))
        {
            return ApiErrors.Problem(400, "invitation.invalid_email");
        }
        if (!TryRelay(configuration, context, hosts, out var origin, out var from))
        {
            return ApiErrors.Problem(503, "invitation.email_unavailable");
        }

        var invitation = await invitations.CreateAsync(request.Invitation, cancellationToken);
        return await DeliverAsync(invitation, request.Invitation.Username, origin!, from!, recipient!, transport,
            "You've been invited to join an association on KomunidadPH.", cancellationToken);
    }

    internal static async Task<IResult> DeliverAsync(InvitationCreated invitation, string username, Uri origin, MailAddress from,
        MailAddress recipient, IInvitationMailTransport transport, string introduction, CancellationToken cancellationToken)
    {
        var link = new UriBuilder(new Uri(origin, "/onboarding/"))
        {
            Fragment = $"tenant={invitation.TenantId:D}&invite={invitation.Id:D}&token={invitation.Token}"
        }.Uri.AbsoluteUri;
        using var mail = new MailMessage(from, recipient)
        {
            Subject = "Your KomunidadPH invitation",
            Body = $"""
                {introduction}

                Account username: {username}
                Accept the invitation: {link}
                Expires: {invitation.ExpiresAt.ToUniversalTime().ToString("u", CultureInfo.InvariantCulture)}

                Keep this link private. It can be used once.
                """
        };
        if (await TrySendAsync(transport, mail, cancellationToken))
        {
            return Results.Json(new { invitation.Id, invitation.TenantId, invitation.ExpiresAt, delivery = "submitted" }, statusCode: 201);
        }
        return Results.Json(new { invitation.Id, invitation.TenantId, invitation.ExpiresAt, delivery = "unconfirmed",
            invitation.Token }, statusCode: 201);
    }

    internal static bool TryRelay(IConfiguration configuration, HttpContext context, AssociationHosts hosts,
        out Uri? origin, out MailAddress? from)
        => TryRelaySettings(configuration, out origin, out from) &&
            (hosts.Find(origin!.IdnHost) is not { } boundTenant || boundTenant == context.Features.Get<VerifiedTenant>()!.Scope.TenantId);

    internal static bool TryRelaySettings(IConfiguration configuration, out Uri? origin, out MailAddress? from)
    {
        from = null;
        var config = configuration.GetSection("InvitationEmail");
        if (!Uri.TryCreate(config["PublicOrigin"], UriKind.Absolute, out origin) ||
            origin.Scheme != Uri.UriSchemeHttps || origin.AbsolutePath != "/" || origin.Query.Length != 0 ||
            origin.Fragment.Length != 0 || origin.UserInfo.Length != 0 ||
            !TryAddress(config["From"], out from) || string.IsNullOrWhiteSpace(config["Host"]) ||
            !int.TryParse(config["Port"] ?? "587", out var port) || port is < 1 or > 65535 ||
            (string.IsNullOrWhiteSpace(config["Username"]) != string.IsNullOrWhiteSpace(config["Password"])))
        {
            return false;
        }
        return true;
    }

    internal static async Task<bool> TrySendAsync(IInvitationMailTransport transport, MailMessage mail, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await transport.SendAsync(mail, deadline.Token);
            return true;
        }
        catch (Exception error) when (error is SmtpException or OperationCanceledException)
        {
            return false;
        }
    }

    internal static bool TryAddress(string? value, out MailAddress? address)
    {
        address = null;
        return value is { Length: > 0 and <= 254 } && MailAddress.TryCreate(value, out address) &&
            string.Equals(value, address.Address, StringComparison.Ordinal);
    }
}
