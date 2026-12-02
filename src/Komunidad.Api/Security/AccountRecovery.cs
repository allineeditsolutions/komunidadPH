using System.Security.Cryptography;
using System.Text.Json;
using Komunidad.Application.Audit;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Api.Security;

internal sealed record RecoveryRequest(string Username, string Code, string Password);
internal sealed record IssuedRecovery(string Code, DateTimeOffset ExpiresAt);

internal sealed class AccountRecovery(IdentityStoreDbContext database, UserManager<ApplicationUser> users,
    ISecurityEventWriter audit, TimeProvider clock)
{
    private const string Provider = "KomunidadPH.Recovery";
    private sealed record StoredCode(string Hash, DateTimeOffset ExpiresAt, string SecurityStamp);

    public async Task<IssuedRecovery?> IssueAsync(string username, bool mfa, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(username, cancellationToken);
        if (user is null || (mfa && (!user.TwoFactorEnabled || user.PasswordHash is null))) { return null; }
        var bytes = RandomNumberGenerator.GetBytes(32);
        var expiry = clock.GetUtcNow().AddMinutes(20);
        var stamp = await users.GetSecurityStampAsync(user);
        var record = new StoredCode(Convert.ToHexString(SHA256.HashData(bytes)), expiry, stamp);
        RequireSuccess(await users.SetAuthenticationTokenAsync(user, Provider, Purpose(mfa), JsonSerializer.Serialize(record)));
        await audit.RecordAsync("recovery." + Purpose(mfa) + "_issued", user.Id, null, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new IssuedRecovery(Convert.ToHexStringLower(bytes), expiry);
    }

    // The authentication endpoint filter owns the transaction for redemption and its audit event.
    public async Task<IResult> RedeemAsync(RecoveryRequest request, bool mfa, CancellationToken cancellationToken)
    {
        var purpose = Purpose(mfa);
        if (request.Code is not { Length: 64 } || !request.Code.All(char.IsAsciiHexDigit) ||
            request.Password is not { Length: > 0 and <= 1024 })
        {
            return await RejectAsync(purpose, cancellationToken);
        }
        var user = await LockUserAsync(request.Username, cancellationToken);
        if (user is null) { return await RejectAsync(purpose, cancellationToken); }
        var value = await users.GetAuthenticationTokenAsync(user, Provider, purpose);
        var record = value is null ? null : JsonSerializer.Deserialize<StoredCode>(value);
        if (record is null || record.ExpiresAt <= clock.GetUtcNow() || record.SecurityStamp != user.SecurityStamp ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(record.Hash),
                SHA256.HashData(Convert.FromHexString(request.Code))))
        {
            return await RejectAsync(purpose, cancellationToken);
        }

        if (mfa)
        {
            if (!user.TwoFactorEnabled || await users.IsLockedOutAsync(user))
            {
                return await RejectAsync(purpose, cancellationToken);
            }
            if (!await users.CheckPasswordAsync(user, request.Password))
            {
                RequireSuccess(await users.AccessFailedAsync(user));
                return await RejectAsync(purpose, cancellationToken);
            }
            RequireSuccess(await users.ResetAuthenticatorKeyAsync(user));
            // Remove any pre-existing Identity recovery codes and require a new authenticator.
            if (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0) is null)
            {
                throw new InvalidOperationException("The account recovery codes could not be cleared.");
            }
            RequireSuccess(await users.SetTwoFactorEnabledAsync(user, false));
        }
        else
        {
            var identityToken = await users.GeneratePasswordResetTokenAsync(user);
            var changed = await users.ResetPasswordAsync(user, identityToken, request.Password);
            if (!changed.Succeeded)
            {
                if (changed.Errors.All(error => error.Code.StartsWith("Password", StringComparison.Ordinal)))
                {
                    await audit.RecordAsync("recovery.password_rejected", null, null, cancellationToken);
                    return ApiErrors.Problem(400, "recovery.password_policy");
                }
                RequireSuccess(changed);
            }
            if (user.LockoutEnd is not null) { RequireSuccess(await users.SetLockoutEndDateAsync(user, null)); }
        }

        RequireSuccess(await users.ResetAccessFailedCountAsync(user));
        RequireSuccess(await users.UpdateSecurityStampAsync(user));
        RequireSuccess(await users.RemoveAuthenticationTokenAsync(user, Provider, "password"));
        RequireSuccess(await users.RemoveAuthenticationTokenAsync(user, Provider, "mfa"));
        await audit.RecordAsync("recovery." + purpose + "_completed", user.Id, null, cancellationToken);
        return Results.NoContent();
    }

    private async Task<ApplicationUser?> LockUserAsync(string? username, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > 256) { return null; }
        var normalized = users.NormalizeName(username);
        var id = await database.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM identity."AspNetUsers"
            WHERE "NormalizedUserName" = {normalized} FOR UPDATE
            """).SingleOrDefaultAsync(cancellationToken);
        if (id == Guid.Empty) { return null; }
        var user = await users.FindByIdAsync(id.ToString());
        if (user is not null) { await database.Entry(user).ReloadAsync(cancellationToken); }
        return user;
    }

    private async Task<IResult> RejectAsync(string purpose, CancellationToken cancellationToken)
    {
        await audit.RecordAsync("recovery." + purpose + "_rejected", null, null, cancellationToken);
        return ApiErrors.Problem(400, "recovery.invalid");
    }

    private static string Purpose(bool mfa) => mfa ? "mfa" : "password";

    private static void RequireSuccess(IdentityResult result)
    {
        if (!result.Succeeded) { throw new InvalidOperationException("The account recovery change could not be saved."); }
    }
}
