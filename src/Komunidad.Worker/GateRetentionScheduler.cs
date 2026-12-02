using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Audit;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Worker;

public sealed class GateRetentionScheduler(IServiceScopeFactory scopes, AuditVerificationHistory directory,
    TimeProvider clock, ILogger<GateRetentionScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        try
        {
            do
            {
                try { await RunSweepAsync(stoppingToken); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogError("Could not check gate retention policies ({ErrorType}).", error.GetType().Name);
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
            try
            {
                await using var database = new KomunidadDbContext(options, new TenantScope(tenantId));
                var removed = await new GateRetention(database).RunBatchAsync(ct);
                if (removed > 0)
                {
                    logger.LogInformation("Gate retention removed {Passes} passes and their associated logs for {TenantId}.",
                        removed, tenantId);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError("Gate retention failed for {TenantId} ({ErrorType}).", tenantId, error.GetType().Name);
            }
        }
    }
}
