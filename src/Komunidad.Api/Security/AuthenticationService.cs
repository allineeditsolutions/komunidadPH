using System.Security.Claims;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Komunidad.Application.Audit;

namespace Komunidad.Api.Security;

public sealed record LoginRequest(string Username, string Password);
public sealed record CodeRequest(string Code);
public sealed record SetupRequest(string Password);

public sealed class AuthenticationService(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
    ISecurityEventWriter audit)
{
    public async Task<IResult> LoginAsync(LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 256 ||
            string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024)
        {
            await RecordAsync("auth.login_failed", null);
            return ApiErrors.Problem(400, "auth.invalid_request");
        }
        // Do not leave an old account signed in while another account awaits MFA.
        await signIn.SignOutAsync();
        var result = await signIn.PasswordSignInAsync(request.Username, request.Password,
            isPersistent: false, lockoutOnFailure: true);
        var actor = result.Succeeded || result.RequiresTwoFactor ? await users.FindByNameAsync(request.Username) : null;
        await RecordAsync(result.RequiresTwoFactor ? "auth.mfa_challenged" :
            result.Succeeded ? "auth.login_succeeded" : "auth.login_failed", actor?.Id);
        if (result.RequiresTwoFactor) { return Results.Json(new { requiresMfa = true }, statusCode: 202); }
        return result.Succeeded ? Results.NoContent() : ApiErrors.Problem(401, "auth.invalid_credentials");
    }

    public async Task<IResult> VerifyMfaAsync(CodeRequest request)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (!IsCode(request.Code))
        {
            await RecordAsync("auth.mfa_failed", user?.Id);
            return ApiErrors.Problem(401, "auth.invalid_credentials");
        }
        var result = await signIn.TwoFactorAuthenticatorSignInAsync(request.Code,
            isPersistent: false, rememberClient: false);
        await RecordAsync(result.Succeeded ? "auth.mfa_verified" : "auth.mfa_failed", user?.Id);
        return result.Succeeded ? Results.NoContent() : ApiErrors.Problem(401, "auth.invalid_credentials");
    }

    public async Task<IResult> SetupMfaAsync(ClaimsPrincipal principal, SetupRequest request)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null) { return ApiErrors.Problem(401, "auth.required"); }
        if (await users.GetTwoFactorEnabledAsync(user))
        {
            await RecordAsync("auth.mfa_failed", user.Id);
            return ApiErrors.Problem(409, "auth.mfa_already_enabled");
        }
        if (string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024 ||
            !(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
        {
            await RecordAsync("auth.mfa_failed", user.Id);
            return ApiErrors.Problem(401, "auth.invalid_credentials");
        }
        var reset = await users.ResetAuthenticatorKeyAsync(user);
        if (!reset.Succeeded) { return ApiErrors.Problem(409, "auth.mfa_setup_failed"); }
        await signIn.RefreshSignInAsync(user);
        await RecordAsync("auth.mfa_setup", user.Id);
        return Results.Ok(new { sharedKey = await users.GetAuthenticatorKeyAsync(user), issuer = "KomunidadPH" });
    }

    public async Task<IResult> EnableMfaAsync(ClaimsPrincipal principal, CodeRequest request)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null) { return ApiErrors.Problem(401, "auth.required"); }
        if (await users.GetTwoFactorEnabledAsync(user))
        {
            await RecordAsync("auth.mfa_failed", user.Id);
            return ApiErrors.Problem(409, "auth.mfa_already_enabled");
        }
        if (await users.IsLockedOutAsync(user) || !IsCode(request.Code) ||
            !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, request.Code))
        {
            await users.AccessFailedAsync(user);
            await RecordAsync("auth.mfa_failed", user.Id);
            return ApiErrors.Problem(401, "auth.invalid_credentials");
        }
        if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded)
        {
            return ApiErrors.Problem(409, "auth.mfa_setup_failed");
        }
        await users.ResetAccessFailedCountAsync(user);
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [new Claim("amr", "mfa")]);
        await RecordAsync("auth.mfa_enrolled", user.Id);
        return Results.NoContent();
    }

    public async Task<IResult> LogoutAsync()
    {
        var actor = Guid.TryParse(signIn.Context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? (Guid?)id : null;
        await signIn.SignOutAsync();
        await RecordAsync("auth.logout", actor);
        return Results.NoContent();
    }

    private static bool IsCode(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);

    private Task RecordAsync(string action, Guid? actor)
        => audit.RecordAsync(action, actor, null, signIn.Context.RequestAborted);
}
