using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Audit;
using Komunidad.Infrastructure.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Worker;

public sealed class MonthlyBillingScheduler(IServiceScopeFactory scopes, AuditVerificationHistory directory,
    TimeProvider clock, ILogger<MonthlyBillingScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), clock);
        try
        {
            do
            {
                try { await RunSweepAsync(stoppingToken); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogError("Could not check for scheduled billing runs ({ErrorType}).", error.GetType().Name);
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task RunSweepAsync(CancellationToken ct)
    {
        var tenants = await directory.ListAssociationIdsAsync(ct);
        await using var scope = scopes.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<KomunidadDbContext>>();
        foreach (var tenantId in tenants)
        {
            ct.ThrowIfCancellationRequested();
            await using var database = new KomunidadDbContext(options, new TenantScope(tenantId));
            var billing = new BillingRateAdministration(database, new AdministrationActor(), clock, new SettingsResolver(database));
            try
            {
                var outcome = await billing.PostScheduledRunAsync(ct);
                if (outcome == ScheduledBillingOutcome.Posted)
                {
                    logger.LogInformation("Scheduled dues posted for {TenantId}.", tenantId);
                }
                else if (outcome == ScheduledBillingOutcome.Blocked)
                {
                    logger.LogWarning("Scheduled dues blocked for {TenantId}. Review the monthly run for missing or invalid billing inputs.", tenantId);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError("Scheduled billing failed for {TenantId} ({ErrorType}).", tenantId, error.GetType().Name);
            }
        }
    }
}
