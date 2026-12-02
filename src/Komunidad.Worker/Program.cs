using Hangfire;
using Komunidad.Infrastructure;
using Komunidad.Infrastructure.Audit;
using Komunidad.Worker;

var command = args.FirstOrDefault() switch
{
    "--prepare-audit-scheduler" or "--queue-audit" or "--audit-status" or "--test-audit-alert" => args[0],
    _ => null
};
var startupArgs = command is null ? args : args[1..];
var builder = Host.CreateApplicationBuilder(startupArgs);
builder.Configuration.AddJsonFile("secrets.json", optional: true).AddEnvironmentVariables().AddCommandLine(startupArgs);
var manualVerification = command is null ? builder.Configuration["verify-audit"] : null;
var connectionString = builder.Configuration.GetConnectionString("Komunidad");
if (command is null && manualVerification is null && builder.Configuration.GetValue<bool>("GateRetention:EnableScheduler"))
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        Console.Error.WriteLine("Scheduled gate retention needs the runtime database connection.");
        Environment.ExitCode = 2;
        return;
    }
    builder.Services.AddHostedService<GateRetentionScheduler>();
}
if (command is null && manualVerification is null && builder.Configuration.GetValue<bool>("Billing:EnableScheduler"))
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        Console.Error.WriteLine("Scheduled billing needs the runtime database connection.");
        Environment.ExitCode = 2;
        return;
    }
    builder.Services.AddHostedService<MonthlyBillingScheduler>();
}
if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.Services.AddKomunidadPersistence(connectionString);
    builder.Services.AddSingleton(new AuditVerificationHistory(connectionString));
    builder.Services.AddScoped<AuditIntegrityCheck>();
}
var schedulerConnection = builder.Configuration.GetConnectionString("AuditScheduler");
if (command == "--prepare-audit-scheduler")
{
    Environment.ExitCode = AuditScheduling.Prepare(schedulerConnection);
    return;
}
AuditAlertPublisher? configuredAlerts;
try { configuredAlerts = manualVerification is null ? AuditAlertPublisher.Configure(builder.Configuration) : null; }
catch (InvalidOperationException error)
{
    Console.Error.WriteLine(error.Message);
    Environment.ExitCode = 2;
    return;
}
using var alerts = configuredAlerts;
if (command == "--test-audit-alert")
{
    if (alerts is null || !await alerts.PublishTestAsync())
    {
        Console.Error.WriteLine("Could not deliver the audit test alert. Check the webhook configuration and receiver.");
        Environment.ExitCode = 2;
        return;
    }
    Console.WriteLine("Audit test alert accepted by the webhook receiver.");
    return;
}
AuditTargets? targets;
try { targets = manualVerification is null ? new AuditTargets(builder.Configuration) : null; }
catch (InvalidOperationException error)
{
    Console.Error.WriteLine(error.Message);
    Environment.ExitCode = command == "--audit-status" ? await AuditScheduling.DeliverStatusAsync(alerts, 2) : 2;
    return;
}
var runScheduler = command is null && targets is not null &&
    (targets.HasExplicitTargets || !string.IsNullOrWhiteSpace(schedulerConnection));
var checkpointConnection = builder.Configuration.GetConnectionString("AuditCheckpoints");
if (!string.IsNullOrWhiteSpace(checkpointConnection))
{
    builder.Services.AddSingleton(new AuditCheckpointStore(checkpointConnection));
}
else if ((runScheduler || command is not null || manualVerification is not null) &&
    builder.Configuration.GetValue<bool>("Audit:RequireCheckpoints"))
{
    Console.Error.WriteLine("Audit checkpoint storage requires ConnectionStrings:AuditCheckpoints.");
    Environment.ExitCode = command == "--audit-status" ? await AuditScheduling.DeliverStatusAsync(alerts, 2) : 2;
    return;
}
if (runScheduler || command == "--queue-audit")
{
    if (string.IsNullOrWhiteSpace(connectionString) ||
        string.IsNullOrWhiteSpace(schedulerConnection))
    {
        Console.Error.WriteLine("Scheduled verification needs both database connections.");
        Environment.ExitCode = 2;
        return;
    }
    builder.Services.AddSingleton(targets!);
    if (alerts is not null) { builder.Services.AddSingleton(alerts); }
    builder.Services.AddScoped<AuditVerificationJob>();
    AuditScheduling.Configure(builder.Services, schedulerConnection, runScheduler);
}
using var host = builder.Build();
if (manualVerification is { } tenantArgument)
{
    if (!Guid.TryParse(tenantArgument, out var tenantId) || tenantId == Guid.Empty ||
        string.IsNullOrWhiteSpace(connectionString))
    {
        Console.Error.WriteLine("Audit verification requires a nonempty tenant UUID and runtime database connection.");
        Environment.ExitCode = 1;
        return;
    }
    await using var scope = host.Services.CreateAsyncScope();
    var verifier = scope.ServiceProvider.GetRequiredService<AuditIntegrityCheck>();
    try
    {
        var result = await verifier.VerifyAsync(tenantId, publish: false, CancellationToken.None);
        var security = await verifier.VerifyAsync(Guid.Empty, publish: false, CancellationToken.None);
        Console.WriteLine("Tenant audit valid: {0}; events checked: {1}; security audit valid: {2}",
            result.IsValid, result.EventsChecked, security.IsValid);
        Environment.ExitCode = result.IsValid && security.IsValid ? 0 : 1;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine("Audit verification could not complete ({0}).", error.GetType().Name);
        Environment.ExitCode = 2;
    }
    return;
}
if (command == "--audit-status")
{
    Environment.ExitCode = await AuditScheduling.CheckStatusAsync(host.Services.GetService<AuditVerificationHistory>(), targets!,
        host.Services.GetService<AuditCheckpointStore>(), alerts);
    return;
}
if (command == "--queue-audit")
{
    Environment.ExitCode = AuditScheduling.Queue(host.Services);
    return;
}
if (runScheduler && !AuditScheduling.Register(host.Services))
{
    Environment.ExitCode = 2;
    return;
}
await host.RunAsync();
