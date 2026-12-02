using System.Net.Http.Headers;

namespace Komunidad.Api.Endpoints;

public interface IResidentSmsTransport
{
    bool Available { get; }
    Task<bool> SendVerificationAsync(string number, string code, CancellationToken ct);
    Task<bool> SendAsync(string number, string message, CancellationToken ct);
}

internal sealed class ResidentSmsGateway(HttpClient client, IConfiguration configuration) : IResidentSmsTransport
{
    public bool Available => GetGateway() is not null;

    public Task<bool> SendVerificationAsync(string number, string code, CancellationToken ct) =>
        SendAsync(number, $"KomunidadPH verification code: {code}. It expires in 10 minutes.", ct);

    public async Task<bool> SendAsync(string number, string message, CancellationToken ct)
    {
        if (GetGateway() is not { } gateway) { return false; }
        using var request = new HttpRequestMessage(HttpMethod.Post, gateway.Endpoint)
        {
            Content = JsonContent.Create(new { to = number, message })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", gateway.Token);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }

    private (Uri Endpoint, string Token)? GetGateway()
    {
        var token = configuration["SmsGateway:BearerToken"];
        if (string.IsNullOrWhiteSpace(token) || token.Any(character => character is < '!' or > '~') ||
            !Uri.TryCreate(configuration["SmsGateway:Endpoint"], UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttps || endpoint.UserInfo.Length != 0 ||
            endpoint.Fragment.Length != 0 || endpoint.Query.Length != 0)
        {
            return null;
        }
        return (endpoint, token);
    }
}
