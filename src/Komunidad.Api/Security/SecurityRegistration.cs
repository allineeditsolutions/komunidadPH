using System.Security.Claims;
using Komunidad.Api.Endpoints;
using Komunidad.Infrastructure.Persistence;
using System.Threading.RateLimiting;
using Komunidad.Application.Tenancy;
using Komunidad.Application.Audit;
using Komunidad.Application.Identity;
using Komunidad.Infrastructure;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace Komunidad.Api.Security;

public static class SecurityRegistration
{
    public static void AddKomunidadSecurity(this WebApplicationBuilder builder, string connectionString)
    {
        var services = builder.Services;
        services.AddKomunidadPersistence(connectionString);
        services.AddHttpContextAccessor();
        services.AddScoped(provider => provider.GetRequiredService<IHttpContextAccessor>()
            .HttpContext?.Features.Get<AuditContext>() ?? new AuditContext());
        services.AddScoped(provider =>
        {
            var user = provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.User;
            Guid? id = Guid.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : null;
            return new AdministrationActor(id, user?.HasClaim("amr", "mfa") == true);
        });
        services.AddSingleton<IPrivacyNoticeProvider, ConfiguredPrivacyNotice>();
        services.AddScoped<PrivacyAcknowledgments>();
        services.AddScoped<PrivacyRequestAdministration>();
        services.AddScoped<MaintenanceAdministration>();
        services.AddScoped<VendorAdministration>();
        services.AddScoped<PropertyPortfolioAdministration>();
        services.AddScoped<DeveloperProjectAdministration>();
        services.AddScoped<DeveloperTeamAdministration>();
        services.AddScoped<VisitorPassAdministration>();
        services.AddScoped<InvitationService>();
        services.AddScoped<IInvitationService>(provider => provider.GetRequiredService<InvitationService>());
        services.AddSingleton<IInvitationMailTransport, SmtpInvitationMailTransport>();
        services.AddHttpClient<PayMongoSandboxClient>(client => client.Timeout = TimeSpan.FromSeconds(12))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient<IResidentSmsTransport, ResidentSmsGateway>(client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<IMembershipAdministration, MembershipAdministration>();
        services.AddScoped<OfficerTurnoverService>();
        services.AddScoped<UnitAccessAdministration>();
        services.AddScoped<SandboxPaymentIntake>();
        services.AddScoped<OpeningBalanceAdministration>();
        services.AddScoped<BillingRateAdministration>();
        services.AddScoped<SettingsAdministration>();
        services.AddScoped<SettingsResolver>();
        services.AddScoped(provider => provider.GetRequiredService<IHttpContextAccessor>()
            .HttpContext?.Features.Get<VerifiedTenant>()?.Scope ?? new TenantScope());
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequiredLength = 12;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddUserStore<ProtectedUserStore>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = IdentityConstants.ApplicationScheme;
            options.DefaultChallengeScheme = IdentityConstants.ApplicationScheme;
            options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
        }).AddIdentityCookies();
        services.AddAuthorization();
        ConfigureCookie(services, IdentityConstants.ApplicationScheme, "__Host-Komunidad.Session", TimeSpan.FromMinutes(30));
        ConfigureCookie(services, IdentityConstants.TwoFactorUserIdScheme, "__Host-Komunidad.Mfa", TimeSpan.FromMinutes(5));
        ConfigureCookie(services, IdentityConstants.TwoFactorRememberMeScheme, "__Host-Komunidad.Remember", TimeSpan.FromMinutes(5));
        ConfigureCookie(services, IdentityConstants.ExternalScheme, "__Host-Komunidad.External", TimeSpan.FromMinutes(5));
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options =>
        {
            const string stampClaim = "komunidad:challenge-stamp";
            options.Events.OnSigningIn = async context =>
            {
                var manager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var id = context.Principal?.FindFirstValue(ClaimTypes.Name);
                var user = id is null ? null : await manager.FindByIdAsync(id);
                if (user is not null && context.Principal?.Identity is ClaimsIdentity identity)
                {
                    identity.AddClaim(new Claim(stampClaim, await manager.GetSecurityStampAsync(user)));
                }
            };
            options.Events.OnValidatePrincipal = async context =>
            {
                var manager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var id = context.Principal?.FindFirstValue(ClaimTypes.Name);
                var user = id is null ? null : await manager.FindByIdAsync(id);
                if (user is null || !user.TwoFactorEnabled ||
                    context.Principal?.FindFirstValue(stampClaim) != await manager.GetSecurityStampAsync(user))
                {
                    context.RejectPrincipal();
                }
            };
        });
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme, options =>
        {
            options.Events.OnValidatePrincipal = async context =>
            {
                await SecurityStampValidator.ValidatePrincipalAsync(context);
                // Stamp checks must not extend the absolute 30-minute ticket lifetime.
                context.ShouldRenew = false;
            };
        });
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.Zero;
            options.OnRefreshingPrincipal = context =>
            {
                // Stamp validation refreshes claims every request. Preserve only the
                // server-issued MFA authentication-method claim from the validated ticket.
                if (context.CurrentPrincipal?.HasClaim("amr", "mfa") == true &&
                    context.NewPrincipal?.Identity is ClaimsIdentity identity)
                {
                    identity.AddClaim(new Claim("amr", "mfa"));
                }
                return Task.CompletedTask;
            };
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "__Host-Komunidad.Csrf";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("invitation-email", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                }));
            options.AddPolicy("billing-email", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                }));
            options.AddPolicy("resident-mobile-send", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5, Window = TimeSpan.FromMinutes(15), QueueLimit = 0
                }));
            options.AddPolicy("resident-mobile-confirm", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                }));
            options.AddPolicy("sms-alerts", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                }));
            options.AddPolicy("privacy-export", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                }));
            options.AddPolicy("gate-pass", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                }));
            options.OnRejected = async (context, cancellationToken) =>
            {
                await context.HttpContext.RequestServices.GetRequiredService<ISecurityEventWriter>()
                    .RecordAsync("auth.rate_limited", null, null, cancellationToken);
                await ApiErrors.Problem(429, "auth.rate_limited").ExecuteAsync(context.HttpContext);
            };
        });
        builder.AddKomunidadKeyProtection();
        services.AddScoped<AuthenticationService>();
        services.AddScoped<AccountRecovery>();
    }

    private static void ConfigureCookie(IServiceCollection services, string scheme, string name, TimeSpan duration)
    {
        services.AddOptions<CookieAuthenticationOptions>(scheme)
            .Configure<TimeProvider>((options, clock) => options.TimeProvider = clock);
        services.Configure<CookieAuthenticationOptions>(scheme, options =>
        {
            options.Cookie.Name = name;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = duration;
            options.SlidingExpiration = false;
            options.Events.OnRedirectToLogin = context =>
            {
                return ApiErrors.Problem(401, "auth.required").ExecuteAsync(context.HttpContext);
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                return ApiErrors.Problem(403, "auth.forbidden").ExecuteAsync(context.HttpContext);
            };
        });
    }
}
