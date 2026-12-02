using Komunidad.Api.Security;
using Microsoft.AspNetCore.Antiforgery;

namespace Komunidad.Api.Endpoints;

public static class IdentityEndpoints
{
    public static void MapIdentityEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/v1/auth").AddEndpointFilter<AuthenticationTransactionFilter>();
        auth.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken })).AllowAnonymous();
        auth.MapPost("/login", (LoginRequest request, AuthenticationService service) => service.LoginAsync(request))
            .AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/mfa/verify", (CodeRequest request, AuthenticationService service) => service.VerifyMfaAsync(request))
            .AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/mfa/setup", (SetupRequest request, HttpContext context, AuthenticationService service) =>
            service.SetupMfaAsync(context.User, request)).RequireAuthorization().RequireRateLimiting("auth");
        auth.MapPost("/mfa/enable", (CodeRequest request, HttpContext context, AuthenticationService service) =>
            service.EnableMfaAsync(context.User, request)).RequireAuthorization().RequireRateLimiting("auth");
        auth.MapPost("/logout", (AuthenticationService service) => service.LogoutAsync()).RequireAuthorization();
        auth.MapPost("/recovery/password", (RecoveryRequest request, AccountRecovery service, CancellationToken cancellationToken) =>
            service.RedeemAsync(request, mfa: false, cancellationToken)).AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/recovery/mfa", (RecoveryRequest request, AccountRecovery service, CancellationToken cancellationToken) =>
            service.RedeemAsync(request, mfa: true, cancellationToken)).AllowAnonymous().RequireRateLimiting("auth");
        auth.MapGet("/me", (HttpContext context) => Results.Ok(new
        {
            userId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            completedMfa = context.User.HasClaim("amr", "mfa")
        })).RequireAuthorization();
    }
}
