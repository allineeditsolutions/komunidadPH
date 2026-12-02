using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class PrivacyRequestAdministration
{
    public async Task<(string Number, string Code)> RequestMobileVerificationAsync(string? input, CancellationToken ct)
    {
        var number = NormalizeMobile(input);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireAsync(review: false, now, ct);
        var contact = await database.ResidentMobileContacts.SingleOrDefaultAsync(row => row.UserId == user, ct);
        if (contact is not null && contact.LastRequestedAt.AddMinutes(1) > now)
        {
            throw new AdministrationException("resident_mobile.retry_later", AdministrationError.Conflict);
        }
        if (contact is null)
        {
            contact = new ResidentMobileContact(database.CurrentTenantId!.Value, user);
            database.ResidentMobileContacts.Add(contact);
        }
        var code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", CultureInfo.InvariantCulture);
        contact.RequestVerification(MobileProtector(user, "number").Protect(number),
            MobileProtector(user, "challenge").Protect(CodeHash(code)), now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (number, code);
    }

    public async Task ConfirmMobileAsync(string? input, CancellationToken ct)
    {
        var code = input?.Trim();
        if (code is not { Length: 8 } || !code.All(char.IsAsciiDigit)) { throw InvalidMobileCode(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireAsync(review: false, now, ct);
        var contact = await database.ResidentMobileContacts.SingleOrDefaultAsync(row => row.UserId == user, ct);
        if (contact?.ProtectedCodeHash is null) { throw InvalidMobileCode(); }
        var valid = false;
        if (contact.ExpiresAt <= now)
        {
            contact.CancelPending();
        }
        else
        {
            var expected = UnprotectMobile(user, "challenge", contact.ProtectedCodeHash);
            valid = expected is not null && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(CodeHash(code)));
            if (valid) { contact.Confirm(); }
            else { contact.RecordFailedAttempt(); }
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (!valid) { throw InvalidMobileCode(); }
    }

    public async Task RemoveMobileAsync(CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var user = await RequireAsync(review: false, clock.GetUtcNow(), ct);
        var contact = await database.ResidentMobileContacts.SingleOrDefaultAsync(row => row.UserId == user, ct);
        contact?.Remove();
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task SetStatementSmsConsentAsync(SaveStatementSmsConsent request, CancellationToken ct)
    {
        if (request.Enabled is not { } enabled) { throw new AdministrationException("statement_sms.invalid_consent"); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var user = await RequireAsync(review: false, clock.GetUtcNow(), ct);
        var contact = await database.ResidentMobileContacts.SingleOrDefaultAsync(row => row.UserId == user, ct);
        if (enabled && MaskMobile(user, contact?.VerifiedNumber) is null)
        {
            throw new AdministrationException("statement_sms.mobile_required", AdministrationError.Conflict);
        }
        if (contact is null || contact.StatementSmsEnabled == enabled) { return; }
        contact.SetStatementSms(enabled);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<ResidentMobileStatus> ReadMobileAsync(Guid user, DateTimeOffset now, CancellationToken ct)
    {
        var contact = await database.ResidentMobileContacts.AsNoTracking().SingleOrDefaultAsync(row => row.UserId == user, ct);
        var verified = MaskMobile(user, contact?.VerifiedNumber);
        return new ResidentMobileStatus(verified, contact?.ExpiresAt > now ? MaskMobile(user, contact.PendingNumber) : null,
            verified is not null && contact!.StatementSmsEnabled);
    }

    private string? MaskMobile(Guid user, string? ciphertext)
    {
        var number = ciphertext is null ? null : ResidentMobileProtection.ReadNumber(protection, database.CurrentTenantId!.Value, user, ciphertext);
        return number is { Length: 13 } ? $"••• {number[^4..]}" : null;
    }

    private string? UnprotectMobile(Guid user, string purpose, string? ciphertext)
    {
        if (ciphertext is null) { return null; }
        try { return MobileProtector(user, purpose).Unprotect(ciphertext); }
        catch (CryptographicException) { return null; }
    }

    private IDataProtector MobileProtector(Guid user, string purpose) =>
        ResidentMobileProtection.Create(protection, database.CurrentTenantId!.Value, user, purpose);

    private static string NormalizeMobile(string? input)
    {
        if (input is not { Length: > 0 and <= 32 }) { throw InvalidMobileNumber(); }
        var number = input.Trim().Replace(" ", "").Replace("-", "");
        if (number.StartsWith("09", StringComparison.Ordinal)) { number = "+63" + number[1..]; }
        else if (number.StartsWith("639", StringComparison.Ordinal)) { number = "+" + number; }
        if (number.Length != 13 || !number.StartsWith("+639", StringComparison.Ordinal) ||
            !number[1..].All(char.IsAsciiDigit)) { throw InvalidMobileNumber(); }
        return number;
    }

    private static string CodeHash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(code)));
    private static AdministrationException InvalidMobileCode() => new("resident_mobile.invalid_code");
    private static AdministrationException InvalidMobileNumber() => new("resident_mobile.invalid_number");
}
