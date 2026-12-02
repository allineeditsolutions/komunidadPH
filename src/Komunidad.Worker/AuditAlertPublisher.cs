using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Komunidad.Worker;

internal sealed record AuditAlert(string Type, string Source, string State, DateTimeOffset ObservedAt,
    int? ExitCode = null, IReadOnlyDictionary<string, int>? Counts = null, string? Target = null, long? Sequence = null);

public sealed class AuditAlertPublisher : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };
    private readonly Uri _endpoint;
    private readonly string _source;
    private readonly AuthenticationHeaderValue? _authorization;

    private AuditAlertPublisher(Uri endpoint, string source, AuthenticationHeaderValue? authorization)
    {
        _endpoint = endpoint;
        _source = source;
        _authorization = authorization;
    }

    public static AuditAlertPublisher? Configure(IConfiguration configuration)
    {
        var settings = configuration.GetSection("AuditAlerts");
        if (string.IsNullOrWhiteSpace(settings["WebhookUrl"])) { return null; }
        if (!Uri.TryCreate(settings["WebhookUrl"], UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)) ||
            endpoint.UserInfo.Length > 0 || endpoint.Fragment.Length > 0)
        {
            throw new InvalidOperationException("AuditAlerts:WebhookUrl must use HTTPS or loopback HTTP.");
        }

        var source = settings["Source"]?.Trim();
        if (string.IsNullOrWhiteSpace(source) || source.Length > 80)
        {
            throw new InvalidOperationException("AuditAlerts:Source must identify the deployment in 1 to 80 characters.");
        }

        var token = settings["BearerToken"];
        if (token?.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)) == true)
        {
            throw new InvalidOperationException("AuditAlerts:BearerToken contains invalid whitespace or control characters.");
        }
        var authorization = string.IsNullOrEmpty(token) ? null : new AuthenticationHeaderValue("Bearer", token);
        return new AuditAlertPublisher(endpoint, source, authorization);
    }

    public Task<bool> PublishStatusAsync(int exitCode, IReadOnlyDictionary<string, int>? counts)
        => PublishAsync(new AuditAlert("audit.status", _source, exitCode switch
        {
            0 => "healthy",
            1 => "unhealthy",
            _ => "check_failed"
        }, DateTimeOffset.UtcNow, ExitCode: exitCode, Counts: counts), CancellationToken.None);

    public Task<bool> PublishIntegrityFailureAsync(string target, long? sequence, CancellationToken cancellationToken)
        => PublishAsync(new AuditAlert("audit.integrity_failure", _source, "invalid", DateTimeOffset.UtcNow,
            Target: target, Sequence: sequence), cancellationToken);

    public Task<bool> PublishTestAsync()
        => PublishAsync(new AuditAlert("audit.test", _source, "test", DateTimeOffset.UtcNow), CancellationToken.None);

    private async Task<bool> PublishAsync(AuditAlert alert, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
            {
                Content = JsonContent.Create(alert, options: JsonOptions)
            };
            request.Headers.Authorization = _authorization;
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    public void Dispose() => _client.Dispose();
}
