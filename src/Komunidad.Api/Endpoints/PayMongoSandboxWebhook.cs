using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Komunidad.Api.Security;
using Komunidad.Infrastructure.Persistence;

namespace Komunidad.Api.Endpoints;

internal static class PayMongoSandboxWebhook
{
    private const int MaxPayloadBytes = 128 * 1024;

    internal static async Task<IResult> ReceiveAsync(Guid tenantId, HttpContext context, IConfiguration configuration,
        AssociationHosts hosts, TimeProvider clock, SandboxPaymentIntake intake, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var settings = PayMongoSandboxSettings.Load(configuration, hosts, tenantId);
        var secret = configuration[$"CheckoutSandbox:Associations:{tenantId:D}:WebhookSecret"];
        if (settings is null || string.IsNullOrWhiteSpace(secret) ||
            !string.Equals(context.Request.Host.Host, settings.PublicOrigin.IdnHost, StringComparison.OrdinalIgnoreCase))
        {
            return Results.NotFound();
        }
        if (context.Request.ContentLength > MaxPayloadBytes) { return Results.StatusCode(413); }
        if (!context.Request.HasJsonContentType()) { return Results.StatusCode(415); }
        if (!TryReadSignature(context.Request.Headers["Paymongo-Signature"].ToString(),
            clock.GetUtcNow().ToUnixTimeSeconds(), out var timestamp, out var signature))
        {
            return Results.Unauthorized();
        }

        var body = new byte[MaxPayloadBytes + 1];
        var length = await context.Request.Body.ReadAtLeastAsync(body, body.Length, false, ct);
        if (length > MaxPayloadBytes) { return Results.StatusCode(413); }
        var payload = body.AsMemory(0, length);
        using var hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret));
        hash.AppendData(Encoding.ASCII.GetBytes(timestamp + "."));
        hash.AppendData(payload.Span);
        if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), signature)) { return Results.Unauthorized(); }

        Guid attempt;
        string? eventId, sessionId, paymentId;
        long total;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var resource = document.RootElement.GetProperty("data");
            eventId = resource.GetProperty("id").GetString();
            var notice = resource.GetProperty("attributes");
            if (resource.GetProperty("type").GetString() != "event" || !IsProviderId(eventId, "evt_") ||
                notice.GetProperty("livemode").ValueKind != JsonValueKind.False)
            {
                return Results.BadRequest();
            }
            if (notice.GetProperty("type").GetString() != "checkout_session.payment.paid") { return Results.NoContent(); }
            var session = notice.GetProperty("data");
            sessionId = session.GetProperty("id").GetString();
            var attributes = session.GetProperty("attributes");
            if (session.GetProperty("type").GetString() != "checkout_session" || !IsProviderId(sessionId, "cs_") ||
                !IsTestResource(attributes))
            {
                return Results.BadRequest();
            }
            if (!Guid.TryParseExact(attributes.GetProperty("reference_number").GetString(), "N", out attempt))
            {
                return Results.NoContent();
            }
            var paid = attributes.GetProperty("payments").EnumerateArray()
                .Where(payment => payment.GetProperty("attributes").GetProperty("status").GetString() == "paid")
                .Take(2).ToArray();
            if (paid.Length != 1) { return Results.BadRequest(); }
            paymentId = paid[0].GetProperty("id").GetString();
            var paymentDetails = paid[0].GetProperty("attributes");
            if (paid[0].GetProperty("type").GetString() != "payment" || !IsProviderId(paymentId, "pay_") ||
                !IsTestResource(paymentDetails) || paymentDetails.GetProperty("currency").GetString() != "PHP" ||
                paymentDetails.GetProperty("source").GetProperty("type").GetString() != "qrph" ||
                !paymentDetails.GetProperty("amount").TryGetInt64(out total) || total < 100)
            {
                return Results.BadRequest();
            }
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return Results.BadRequest();
        }
        var result = await intake.RecordAsync(tenantId, attempt, sessionId!, eventId!, paymentId!, total, ct);
        return result switch
        {
            "Recorded" or "Unknown" => Results.NoContent(),
            "Pending" => Results.StatusCode(503),
            _ => Results.Conflict()
        };
    }

    private static bool IsTestResource(JsonElement attributes)
        => !attributes.TryGetProperty("livemode", out var mode) || mode.ValueKind == JsonValueKind.False;

    private static bool IsProviderId(string? value, string prefix)
        => value is { Length: <= 100 } && value.Length > prefix.Length && value.StartsWith(prefix, StringComparison.Ordinal) &&
            value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static bool TryReadSignature(string header, long now, out string timestamp, out byte[] signature)
    {
        timestamp = "";
        signature = new byte[32];
        if (header.Length > 512) { return false; }
        string? test = null;
        foreach (var field in header.Split(','))
        {
            var part = field.Trim();
            if (part.StartsWith("t=", StringComparison.Ordinal))
            {
                if (timestamp.Length != 0 || part.Length == 2) { return false; }
                timestamp = part[2..];
            }
            else if (part.StartsWith("te=", StringComparison.Ordinal))
            {
                if (test is not null) { return false; }
                test = part[3..];
            }
        }
        return long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) &&
            seconds >= now - 300 && seconds <= now + 300 && test is { Length: 64 } &&
            Convert.FromHexString(test, signature, out _, out _) == System.Buffers.OperationStatus.Done;
    }
}
