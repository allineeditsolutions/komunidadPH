using Komunidad.Api;
using Komunidad.Api.Endpoints;
using Komunidad.Api.Security;
using Komunidad.Infrastructure.Audit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var bootstrap = args is ["bootstrap-association", ..];
var recoveryCommand = args is ["issue-recovery", ..];
var startupArgs = bootstrap || recoveryCommand ? [] : args;
var builder = WebApplication.CreateBuilder(startupArgs);
builder.Configuration.AddJsonFile("secrets.json", optional: true).AddEnvironmentVariables().AddCommandLine(startupArgs);
if (bootstrap || recoveryCommand) { builder.Logging.ClearProviders(); }
builder.Services.AddProblemDetails();
var connectionString = builder.Configuration.GetConnectionString("Komunidad");
builder.Services.AddSingleton(new DatabaseReadiness(connectionString));
builder.Services.AddHealthChecks().AddCheck<DatabaseReadiness>("database", timeout: TimeSpan.FromSeconds(5));
var databaseConfigured = !string.IsNullOrWhiteSpace(connectionString);
var proxyConfigured = !bootstrap && !recoveryCommand &&
    builder.AddTrustedProxy(builder.Environment.IsProduction() && databaseConfigured);
if (!bootstrap && !recoveryCommand)
{
    builder.Services.AddSingleton(new AssociationHosts(builder.Configuration));
}
if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.AddKomunidadSecurity(connectionString);
    if (!bootstrap && !recoveryCommand)
    {
        builder.Services.AddScoped<ComplianceReminderDelivery>();
        if (builder.Configuration.GetValue<bool>("Compliance:EnableEmailReminders"))
        {
            builder.Services.AddSingleton(new AuditVerificationHistory(connectionString));
            builder.Services.AddHostedService<ComplianceReminderScheduler>();
        }
    }
}
var app = builder.Build();
if (bootstrap || recoveryCommand)
{
    await using var commandHost = app;
    Environment.ExitCode = bootstrap
        ? await AssociationBootstrapCommand.RunAsync(app.Services, args, databaseConfigured)
        : await RecoveryCommand.RunAsync(app.Services, args, databaseConfigured);
    return;
}
if (proxyConfigured) { app.UseForwardedHeaders(); }
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/onboarding") || context.Request.Path.StartsWithSegments("/p"))
    {
        context.Response.Headers.ContentSecurityPolicy =
            "default-src 'none'; script-src 'self'; style-src 'self'; font-src 'self'; img-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
    }
    await next(context);
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapGet("/p/", (HttpContext context, IWebHostEnvironment environment) =>
{
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    return Results.File(Path.Combine(environment.WebRootPath, "onboarding", "index.html"), "text/html; charset=utf-8");
}).AllowAnonymous();
app.MapGet("/api/v1/association-context", (HttpContext context, AssociationHosts hosts) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return hosts.Find(context.Request.Host.Host) is { } id ? Results.Ok(new { tenantId = id }) : Results.NoContent();
}).AllowAnonymous();
if (!string.IsNullOrWhiteSpace(connectionString))
{
    app.UseRouting();
    app.UseAuthentication();
    app.UseMiddleware<AuditRequestMiddleware>();
    app.UseRateLimiter();
    app.UseMiddleware<CsrfMiddleware>();
    app.UseMiddleware<TenantAccessMiddleware>();
    app.UseAuthorization();
    app.MapIdentityEndpoints();
    app.MapAssociationEndpoints();
    app.MapAuditEndpoints();
    app.MapMembershipEndpoints();
    app.MapPrivacyEndpoints();
    app.MapVisitorPassEndpoints();
    app.MapUnitEndpoints();
    app.MapPost("/webhooks/paymongo/sandbox/{tenantId:guid}", PayMongoSandboxWebhook.ReceiveAsync).AllowAnonymous();
    app.MapOpeningBalanceEndpoints();
    app.MapBillingEndpoints();
    app.MapExpenseEndpoints();
    app.MapMaintenanceEndpoints();
    app.MapVendorEndpoints();
    app.MapDeveloperProjectEndpoints();
    app.MapBudgetEndpoints();
    app.MapFinanceReportEndpoints();
    app.MapSettingsEndpoints();
}
app.Run();

public partial class Program;
