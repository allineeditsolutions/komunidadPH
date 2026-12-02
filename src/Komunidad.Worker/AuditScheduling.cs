using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.PostgreSql.Factories;
using Komunidad.Infrastructure.Audit;

namespace Komunidad.Worker;

internal static class AuditScheduling
{
    public static void Configure(IServiceCollection services, string connection, bool runServer)
    {
        services.AddHangfire(config => config.SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(connection), new PostgreSqlStorageOptions
            {
                PrepareSchemaIfNecessary = false,
                UseSlidingInvisibilityTimeout = true
            }));
        if (runServer)
        {
            services.AddHangfireServer(options =>
            {
                options.Queues = [AuditVerificationJob.QueueName];
                options.WorkerCount = 1;
            });
        }
    }

    public static int Prepare(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            Console.Error.WriteLine("Audit scheduler preparation requires ConnectionStrings:AuditScheduler.");
            return 2;
        }
        try
        {
            var options = new PostgreSqlStorageOptions
            {
                PrepareSchemaIfNecessary = true,
                AllowDegradedModeWithoutStorage = false
            };
            var storage = new PostgreSqlStorage(new NpgsqlConnectionFactory(connection, options), options);
            using var storageConnection = storage.GetConnection();
            Console.WriteLine("Audit scheduler storage is ready.");
            return 0;
        }
        catch (Exception error) { return Unavailable("Audit scheduler preparation", error); }
    }

    public static bool Register(IServiceProvider services)
    {
        try
        {
            services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<AuditVerificationJob>(
                "komunidad-audit-verification", job => job.RunAsync(CancellationToken.None), Cron.Daily(),
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc, MisfireHandling = MisfireHandlingMode.Relaxed });
            return true;
        }
        catch (Exception error)
        {
            Unavailable("Daily audit schedule registration", error);
            return false;
        }
    }

    public static int Queue(IServiceProvider services)
    {
        try
        {
            var id = services.GetRequiredService<IBackgroundJobClient>()
                .Enqueue<AuditVerificationJob>(job => job.RunAsync(CancellationToken.None));
            Console.WriteLine("Queued audit verification job {0}.", id);
            return 0;
        }
        catch (Exception error) { return Unavailable("Audit verification enqueue", error); }
    }

    public static async Task<int> CheckStatusAsync(AuditVerificationHistory? history, AuditTargets targets,
        AuditCheckpointStore? checkpoints, AuditAlertPublisher? alerts)
    {
        var exitCode = 2;
        IReadOnlyDictionary<string, int>? counts = null;
        if (history is null)
        {
            Console.Error.WriteLine("Audit status needs the runtime database connection.");
        }
        else
        {
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var discovered = await targets.ResolveAsync(history, checkpoints, deadline.Token);
                var status = await history.ReadStatusAsync(discovered, deadline.Token);
                foreach (var row in status)
                {
                    Console.WriteLine("target={0} status={1} finished_at={2:O}", AuditTargets.Label(row.Target), row.Status, row.FinishedAt);
                }
                counts = status.GroupBy(row => row.Status).ToDictionary(group => group.Key, group => group.Count());
                exitCode = status.All(row => row.Status == "healthy") ? 0 : 1;
            }
            catch (Exception error) { Unavailable("Audit status", error); }
        }

        return await DeliverStatusAsync(alerts, exitCode, counts);
    }

    public static async Task<int> DeliverStatusAsync(AuditAlertPublisher? alerts, int exitCode,
        IReadOnlyDictionary<string, int>? counts = null)
    {
        if (alerts is not null && !await alerts.PublishStatusAsync(exitCode, counts))
        {
            Console.Error.WriteLine("Could not deliver the audit status webhook.");
            return 2;
        }
        return exitCode;
    }

    private static int Unavailable(string operation, Exception error)
    {
        Console.Error.WriteLine("{0} could not complete ({1}).", operation, error.GetType().Name);
        return 2;
    }
}
