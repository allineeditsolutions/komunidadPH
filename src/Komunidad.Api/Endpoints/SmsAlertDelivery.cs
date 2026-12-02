using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;

namespace Komunidad.Api.Endpoints;

internal static class SmsAlertDelivery
{
    internal static Task<KeyValuePair<Guid, bool?>[]> DispatchAsync(IReadOnlyList<SmsRecipient> recipients,
        IReadOnlyDictionary<Guid, string> current, Guid tenant, IDataProtectionProvider protection, IResidentSmsTransport transport,
        string message, CancellationToken ct) => Task.WhenAll(recipients.Select(async recipient =>
    {
        bool? submitted = null;
        if (current.TryGetValue(recipient.UserId, out var encrypted) && encrypted == recipient.EncryptedNumber &&
            ResidentMobileProtection.ReadNumber(protection, tenant, recipient.UserId, encrypted) is { } number)
        {
            try { submitted = await transport.SendAsync(number, message, ct); }
            catch (OperationCanceledException) { submitted = false; }
        }
        return KeyValuePair.Create(recipient.UserId, submitted);
    }));
}
