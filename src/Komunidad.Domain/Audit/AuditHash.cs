using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Komunidad.Domain.Audit;

public static class AuditHash
{
    public static readonly string Genesis = new('0', 64);

    public static string Compute(string previousHash, string canonicalPayload)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(previousHash + canonicalPayload)));

    public static bool MatchesEnvelope(AuditEvent entry)
    {
        try
        {
            using var document = JsonDocument.Parse(entry.Payload);
            var payload = document.RootElement;
            return payload.GetProperty("version").GetInt32() == 1 &&
                   payload.GetProperty("tenantId").GetGuid() == entry.TenantId &&
                   payload.GetProperty("sequence").GetInt64() == entry.Sequence;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }
}
