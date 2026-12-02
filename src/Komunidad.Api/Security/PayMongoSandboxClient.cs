using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Komunidad.Application.Tenancy;

namespace Komunidad.Api.Security;

internal sealed class PayMongoSandboxSettings(string secretKey, Uri publicOrigin)
{
    internal string SecretKey { get; } = secretKey;
    internal Uri PublicOrigin { get; } = publicOrigin;

    internal static PayMongoSandboxSettings? Load(IConfiguration configuration, AssociationHosts hosts, Guid tenant)
    {
        var section = configuration.GetSection($"CheckoutSandbox:Associations:{tenant:D}");
        var key = section["SecretKey"];
        if (section["MerchantMode"] != "AssociationOwned" || key is null || key.Length <= 8 ||
            !key.StartsWith("sk_test_", StringComparison.Ordinal) || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ||
            !Uri.TryCreate(section["PublicOrigin"], UriKind.Absolute, out var origin) ||
            origin.Scheme != Uri.UriSchemeHttps || origin.HostNameType != UriHostNameType.Dns ||
            origin.UserInfo.Length != 0 || origin.PathAndQuery != "/" || origin.Fragment.Length != 0 ||
            (hosts.Find(origin.IdnHost) is { } bound && bound != tenant))
        {
            return null;
        }
        return new PayMongoSandboxSettings(key, origin);
    }
}

internal sealed class PayMongoSandboxClient(HttpClient client)
{
    internal async Task<(string Id, string Url)?> CreateAsync(PayMongoSandboxSettings settings, Guid tenant, Guid unit,
        StartSandboxCheckout quote, CancellationToken ct)
    {
        var returnUrl = new UriBuilder(new Uri(settings.PublicOrigin, "/onboarding/"))
        {
            Query = $"association={tenant:D}&sandboxUnit={unit:D}&sandboxAttempt={quote.Id:D}"
        }.Uri.AbsoluteUri;
        var items = new List<object> { new { name = "Association dues", amount = quote.AmountCentavos, currency = "PHP", quantity = 1 } };
        if (quote.FeeCentavos > 0)
        {
            items.Add(new { name = "Convenience fee", amount = quote.FeeCentavos, currency = "PHP", quantity = 1 });
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.paymongo.com/v2/checkout_sessions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes(settings.SecretKey + ":")));
        request.Content = JsonContent.Create(new { data = new { attributes = new
        {
            line_items = items,
            payment_method_types = new[] { "qrph" },
            reference_number = quote.Id.ToString("N"),
            success_url = returnUrl,
            cancel_url = returnUrl,
            pass_on_fees = false,
            send_email_receipt = false
        } } });
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) { return null; }
            using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var resource = result.RootElement.GetProperty("data");
            var id = resource.GetProperty("id").GetString();
            var attributes = resource.GetProperty("attributes");
            var url = attributes.GetProperty("checkout_url").GetString();
            if (attributes.GetProperty("livemode").ValueKind != JsonValueKind.False ||
                id is null || id.Length is < 4 or > 100 || !id.StartsWith("cs_", StringComparison.Ordinal) ||
                !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ||
                url is null || url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out var checkout) ||
                checkout.Scheme != Uri.UriSchemeHttps || checkout.IdnHost != "checkout.paymongo.com" ||
                !checkout.IsDefaultPort || checkout.UserInfo.Length != 0)
            {
                return null;
            }
            return (id, checkout.AbsoluteUri);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or
            JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}
