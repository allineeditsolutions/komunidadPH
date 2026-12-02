using System.Text.Json;
using System.Diagnostics;
using System.Threading.Channels;
using Komunidad.Application.Audit;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Audit;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Audit;
using Komunidad.Infrastructure.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Komunidad.IntegrationTests;

[Collection("PostgreSQL")]
public sealed class AuditTrailTests(PostgresFixture database)
{
    private KomunidadDbContext Context(Guid tenant, AuditContext? audit = null, string? connectionString = null)
        => new(Options(connectionString), new TenantScope(tenant), audit);

    private DbContextOptions<KomunidadDbContext> Options(string? connectionString = null)
        => new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(connectionString ?? database.AppConnectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "komunidad")).Options;

    private IdentityStoreDbContext IdentityContext() => new(new DbContextOptionsBuilder<IdentityStoreDbContext>()
        .UseNpgsql(database.AppConnectionString).Options);

    private async Task<Guid> SeedAsync()
    {
        var tenant = Guid.NewGuid();
        await using var context = Context(tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        context.Associations.Add(new Association(tenant, "PRIVATE synthetic association", AssociationType.Hoa));
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return tenant;
    }

    private async Task<AuditVerification> VerifyAsync(Guid tenant)
    {
        await using var identity = IdentityContext();
        return await new AuditVerifier(Options(), identity).VerifyTenantAsync(tenant, CancellationToken.None);
    }

    [Fact]
    public async Task RawSqlChangesAreAuditedWithActorAndRedactedSnapshots()
    {
        var tenant = await SeedAsync();
        var actor = Guid.NewGuid();
        var request = Guid.NewGuid();
        await using (var context = Context(tenant, new AuditContext(actor, request)))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await context.Database.ExecuteSqlRawAsync("UPDATE komunidad.associations SET name = 'SECRET name' WHERE tenant_id = current_setting('app.tenant_id')::uuid");
            await transaction.CommitAsync();
        }
        await using var reader = Context(tenant);
        await using var readTransaction = await reader.Database.BeginTransactionAsync();
        var events = await reader.AuditEvents.AsNoTracking().OrderBy(x => x.Sequence).ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.DoesNotContain("PRIVATE", events[0].Payload);
        Assert.DoesNotContain("SECRET", events[1].Payload);
        using var payload = JsonDocument.Parse(events[1].Payload);
        Assert.Equal("association.update", payload.RootElement.GetProperty("action").GetString());
        Assert.Equal(actor, payload.RootElement.GetProperty("actorId").GetGuid());
        Assert.Equal(request, payload.RootElement.GetProperty("requestId").GetGuid());
        Assert.Equal("[redacted]", payload.RootElement.GetProperty("before").GetProperty("name").GetString());
        Assert.Equal("[redacted]", payload.RootElement.GetProperty("after").GetProperty("name").GetString());
        // Dispose the read transaction before using the single-connection pool again.
        await readTransaction.DisposeAsync();
        Assert.True((await VerifyAsync(tenant)).IsValid);
    }

    [Fact]
    public async Task BusinessChangeAndAuditRollbackTogetherWithoutSequenceGaps()
    {
        var tenant = await SeedAsync();
        await using (var context = Context(tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await context.Database.ExecuteSqlRawAsync("UPDATE komunidad.associations SET name = 'Rolled back'");
            Assert.Equal(2, await context.AuditEvents.CountAsync());
            await transaction.RollbackAsync();
        }
        var result = await VerifyAsync(tenant);
        Assert.True(result.IsValid);
        Assert.Equal(1, result.EventsChecked);
        await using var committed = Context(tenant);
        await using var committedTransaction = await committed.Database.BeginTransactionAsync();
        await committed.Database.ExecuteSqlRawAsync("UPDATE komunidad.associations SET association_type = 'Condominium'");
        Assert.Equal(new long[] { 1, 2 }, await committed.AuditEvents.OrderBy(x => x.Sequence).Select(x => x.Sequence).ToArrayAsync());
    }

    [Fact]
    public async Task AuditFailureRollsBackBusinessMutation()
    {
        var tenant = await SeedAsync();
        await using (var context = Context(tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await context.Database.ExecuteSqlRawAsync("SELECT set_config('app.actor_id', 'invalid-uuid', true)");
            await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(
                "UPDATE komunidad.associations SET name = 'Must not persist'"));
            await transaction.RollbackAsync();
        }
        await using var reader = Context(tenant);
        await using var readTransaction = await reader.Database.BeginTransactionAsync();
        Assert.Equal("PRIVATE synthetic association", (await reader.Associations.SingleAsync()).Name);
        Assert.Single(await reader.AuditEvents.ToListAsync());
    }

    [Fact]
    public async Task TenantAuditHistoryIsIsolatedAndCannotBeForgedOrMutated()
    {
        var tenant = await SeedAsync();
        await using (var stranger = Context(Guid.NewGuid()))
        await using (var transaction = await stranger.Database.BeginTransactionAsync())
        {
            Assert.Empty(await stranger.AuditEvents.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await stranger.AuditHeads.IgnoreQueryFilters().ToListAsync());
        }
        foreach (var sql in new[]
                 {
                     "UPDATE komunidad.audit_events SET hash = repeat('f', 64)",
                     "DELETE FROM komunidad.audit_events",
                     "TRUNCATE komunidad.audit_events",
                     "INSERT INTO komunidad.audit_events SELECT * FROM komunidad.audit_events",
                     "UPDATE komunidad.audit_heads SET sequence = 0",
                     "SELECT komunidad.append_audit(NULL, 'forged', 'association', '', NULL, NULL)",
                     "SELECT * FROM identity.security_events"
                 })
        {
            await using var context = Context(tenant);
            await using var transaction = await context.Database.BeginTransactionAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    [Fact]
    public async Task EvenTableOwnerCannotRewriteHistoryWithoutDisablingGuard()
    {
        var tenant = await SeedAsync();
        await using var owner = Context(tenant, connectionString: database.MigratorConnectionString);
        await using var transaction = await owner.Database.BeginTransactionAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(
            "UPDATE komunidad.audit_events SET payload = 'tampered'"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerificationDetectsPrivilegedTamperingAndTailDeletion(bool deleteTail)
    {
        var tenant = await SeedAsync();
        await using (var owner = Context(tenant, connectionString: database.MigratorConnectionString))
        await using (var transaction = await owner.Database.BeginTransactionAsync())
        {
            await owner.Database.ExecuteSqlRawAsync("ALTER TABLE komunidad.audit_events DISABLE TRIGGER audit_immutable");
            await owner.Database.ExecuteSqlRawAsync(deleteTail
                ? "DELETE FROM komunidad.audit_events"
                : "UPDATE komunidad.audit_events SET payload = replace(payload, 'association.insert', 'association.delete')");
            await owner.Database.ExecuteSqlRawAsync("ALTER TABLE komunidad.audit_events ENABLE TRIGGER audit_immutable");
            await transaction.CommitAsync();
        }
        Assert.False((await VerifyAsync(tenant)).IsValid);
    }

    [Fact]
    public async Task ConcurrentSemanticAppendsProduceOneLinearChain()
    {
        var tenant = await SeedAsync();
        var parallelConnection = new NpgsqlConnectionStringBuilder(database.AppConnectionString) { MaxPoolSize = 8 }.ConnectionString;
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var context = Context(tenant, new AuditContext(Guid.NewGuid(), Guid.NewGuid()), parallelConnection);
            await using var transaction = await context.Database.BeginTransactionAsync();
            await context.Database.ExecuteSqlRawAsync("SELECT komunidad.record_tenant_access()");
            await transaction.CommitAsync();
        }));
        var result = await VerifyAsync(tenant);
        Assert.True(result.IsValid);
        Assert.Equal(9, result.EventsChecked);
    }

    [Fact]
    public async Task PrivateSecurityEventsAreAppendOnlyRedactedAndTransactional()
    {
        await using var identity = IdentityContext();
        var writer = new SecurityEventWriter(identity, new AuditContext(null, Guid.NewGuid()));
        await writer.RecordAsync("auth.login_failed", null, null, CancellationToken.None);
        Assert.True(await new AuditVerifier(Options(), identity).VerifySecurityAsync(CancellationToken.None));
        await using (var transaction = await identity.Database.BeginTransactionAsync())
        {
            await writer.RecordAsync("auth.mfa_failed", Guid.NewGuid(), null, CancellationToken.None);
            await transaction.RollbackAsync();
        }
        Assert.True(await new AuditVerifier(Options(), identity).VerifySecurityAsync(CancellationToken.None));
        await Assert.ThrowsAsync<PostgresException>(() => writer.RecordAsync("password=SECRET", null, null, CancellationToken.None));
        await using var owner = new NpgsqlConnection(database.MigratorConnectionString);
        await owner.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT payload FROM identity.security_events ORDER BY sequence DESC LIMIT 1", owner);
        var payload = (string)(await command.ExecuteScalarAsync())!;
        Assert.DoesNotContain("SECRET", payload);
        using var json = JsonDocument.Parse(payload);
        Assert.Equal("auth.login_failed", json.RootElement.GetProperty("action").GetString());
    }

    [Fact]
    public async Task ReaderUsesBoundedSequenceCursor()
    {
        var tenant = await SeedAsync();
        await using (var context = Context(tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await context.Database.ExecuteSqlRawAsync("UPDATE komunidad.associations SET association_type = 'Condominium'");
            await transaction.CommitAsync();
        }
        await using var readerContext = Context(tenant);
        var reader = new AuditReader(readerContext);
        var first = await reader.ReadAsync(0, 1, CancellationToken.None);
        Assert.Equal(1, Assert.Single(first.Items).Sequence);
        Assert.Equal(1, first.NextCursor);
        var second = await reader.ReadAsync(first.NextCursor!.Value, 1, CancellationToken.None);
        Assert.Equal(2, Assert.Single(second.Items).Sequence);
        Assert.Null(second.NextCursor);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadAsync(0, 101, CancellationToken.None));
    }

    [Fact]
    public async Task SecurityHistoryGuardAndVerifierDetectPrivilegedCorruption()
    {
        await using var identity = IdentityContext();
        await new SecurityEventWriter(identity, new AuditContext())
            .RecordAsync("auth.login_failed", null, null, CancellationToken.None);
        await using var owner = new NpgsqlConnection(database.MigratorConnectionString);
        await owner.OpenAsync();
        await using (var transaction = await owner.BeginTransactionAsync())
        {
            await using var mutation = new NpgsqlCommand("DELETE FROM identity.security_events", owner, transaction);
            var error = await Assert.ThrowsAsync<PostgresException>(() => mutation.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
            await transaction.RollbackAsync();
        }
        await using (var transaction = await owner.BeginTransactionAsync())
        {
            await using var tamper = new NpgsqlCommand("""
                ALTER TABLE identity.security_events DISABLE TRIGGER security_immutable;
                UPDATE identity.security_events SET payload = 'invalid-json';
                SELECT identity.verify_security_chain();
                """, owner, transaction);
            Assert.False((bool)(await tamper.ExecuteScalarAsync())!);
            await transaction.RollbackAsync();
        }
        Assert.True(await new AuditVerifier(Options(), identity).VerifySecurityAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WorkerCommandReportsValidAndCorruptedChains()
    {
        var tenant = await SeedAsync();
        var healthy = await RunWorkerAsync(tenant, "--verify-audit", tenant.ToString());
        Assert.Equal(0, healthy.ExitCode);
        Assert.Contains("Tenant audit valid:", healthy.Output);
        Assert.Empty(healthy.Errors);
        await CorruptTenantAsync(tenant);
        var invalid = await RunWorkerAsync(tenant, "--verify-audit", tenant.ToString());
        Assert.Equal(1, invalid.ExitCode);
        Assert.Contains("Tenant audit valid: False", invalid.Output);
        Assert.Empty(invalid.Errors);
    }

    [Fact]
    public async Task ScheduledAuditPersistsAcrossWorkerRestartsAndReportsMissingStaleAndInvalidRuns()
    {
        var tenant = await SeedAsync();
        await database.PrepareAuditSchedulerDatabaseAsync();
        var missing = await RunWorkerAsync(tenant, "--audit-status");
        Assert.Equal(1, missing.ExitCode);
        Assert.Contains($"target={tenant:D} status=missing", missing.Output);

        var prepared = await RunWorkerAsync(tenant, "--prepare-audit-scheduler");
        Assert.True(prepared.ExitCode == 0, prepared.Errors);
        var queued = await RunWorkerAsync(tenant, "--queue-audit");
        Assert.True(queued.ExitCode == 0, queued.Errors);
        await RunScheduledJobAsync(tenant, "healthy");
        Assert.Equal(0, (await RunWorkerAsync(tenant, "--audit-status")).ExitCode);

        await using (var scheduler = new NpgsqlConnection(database.AuditSchedulerConnectionString))
        {
            await scheduler.OpenAsync();
            await using var cron = new NpgsqlCommand("""
                SELECT value FROM hangfire.hash WHERE key = 'recurring-job:komunidad-audit-verification' AND field = 'Cron'
                """, scheduler);
            Assert.Equal("0 0 * * *", await cron.ExecuteScalarAsync());
        }

        await using (var owner = new NpgsqlConnection(database.MigratorConnectionString))
        {
            await owner.OpenAsync();
            await using var age = new NpgsqlCommand("""
                UPDATE komunidad.audit_verification_runs SET finished_at = clock_timestamp() - interval '27 hours'
                WHERE target = @target
                """, owner);
            age.Parameters.AddWithValue("target", tenant);
            Assert.True(await age.ExecuteNonQueryAsync() > 0);
        }
        var stale = await RunWorkerAsync(tenant, "--audit-status");
        Assert.Equal(1, stale.ExitCode);
        Assert.Contains($"target={tenant:D} status=stale", stale.Output);

        var history = new AuditVerificationHistory(database.AppConnectionString);
        await history.RecordAsync(tenant, "error", null, null, CancellationToken.None);
        var failed = await RunWorkerAsync(tenant, "--audit-status");
        Assert.Equal(1, failed.ExitCode);
        Assert.Contains($"target={tenant:D} status=error", failed.Output);

        await CorruptTenantAsync(tenant);
        var requeued = await RunWorkerAsync(tenant, "--queue-audit");
        Assert.True(requeued.ExitCode == 0, requeued.Errors);
        await RunScheduledJobAsync(tenant, "invalid");
        var invalid = await RunWorkerAsync(tenant, "--audit-status");
        Assert.Equal(1, invalid.ExitCode);
        Assert.Contains($"target={tenant:D} status=invalid", invalid.Output);
        Assert.Contains("target=security status=healthy", invalid.Output);
    }

    [Fact]
    public async Task AutomaticAuditDiscoversAssociationsProvisionedWhileTheWorkerIsRunning()
    {
        var first = await SeedAsync();
        var missing = await RunWorkerAsync(null, "--audit-status");
        Assert.Equal(1, missing.ExitCode);
        Assert.Contains($"target={first:D} status=missing", missing.Output);
        Assert.Contains($"target={database.PreDiscoveryAssociation:D} status=", missing.Output);
        Assert.Contains("target=security status=", missing.Output);

        await database.PrepareAuditSchedulerDatabaseAsync();
        var prepared = await RunWorkerAsync(null, "--prepare-audit-scheduler");
        Assert.True(prepared.ExitCode == 0, prepared.Errors);
        using var worker = Process.Start(WorkerStart(null, []))!;
        var output = worker.StandardOutput.ReadToEndAsync();
        var errors = worker.StandardError.ReadToEndAsync();
        try
        {
            await QueueAndWaitAsync(first);
            var added = await SeedAsync();
            await QueueAndWaitAsync(added);

            var report = await RunWorkerAsync(null, "--audit-status");
            Assert.Contains($"target={added:D} status=healthy", report.Output);
            var explicitReport = await RunWorkerAsync(first, "--audit-status");
            Assert.Equal(0, explicitReport.ExitCode);
            Assert.DoesNotContain($"target={added:D}", explicitReport.Output);
        }
        finally
        {
            if (!worker.HasExited) { worker.Kill(entireProcessTree: true); }
            await worker.WaitForExitAsync();
        }

        async Task QueueAndWaitAsync(Guid association)
        {
            var queued = await RunWorkerAsync(null, "--queue-audit");
            Assert.True(queued.ExitCode == 0, queued.Errors);
            var history = new AuditVerificationHistory(database.AppConnectionString);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            while (!worker.HasExited && !deadline.IsCancellationRequested)
            {
                var rows = await history.ReadStatusAsync([association], CancellationToken.None);
                if (rows[0].Status == "healthy") { return; }
                await Task.Delay(250);
            }
            if (!worker.HasExited) { worker.Kill(entireProcessTree: true); }
            await worker.WaitForExitAsync();
            Assert.Fail($"Worker did not verify {association:D}.{Environment.NewLine}{await output}{Environment.NewLine}{await errors}");
        }
    }

    [Fact]
    public async Task AuditDirectoryIsTransactionalAndDoesNotExposeAssociationRows()
    {
        var rolledBack = Guid.NewGuid();
        await using (var context = Context(rolledBack))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            context.Associations.Add(new Association(rolledBack, "Uncommitted synthetic association", AssociationType.Hoa));
            await context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        var history = new AuditVerificationHistory(database.AppConnectionString);
        var targets = await history.ListAssociationIdsAsync(CancellationToken.None);
        Assert.Contains(database.PreDiscoveryAssociation, targets);
        Assert.DoesNotContain(rolledBack, targets);

        await using var runtime = new NpgsqlConnection(database.AppConnectionString);
        await runtime.OpenAsync();
        await using var rows = new NpgsqlCommand("SELECT count(*) FROM komunidad.associations", runtime);
        Assert.Equal(0L, await rows.ExecuteScalarAsync());
        await using var write = new NpgsqlCommand("DELETE FROM komunidad.audit_association_targets", runtime);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    [Fact]
    public async Task ExternalCheckpointAcceptsAppendsAndRejectsAConsistentRewrite()
    {
        var tenant = await SeedAsync();
        await database.PrepareAuditCheckpointDatabaseAsync();
        await database.PrepareAuditSchedulerDatabaseAsync();
        var prepared = await RunWorkerAsync(tenant, "--prepare-audit-scheduler");
        Assert.True(prepared.ExitCode == 0, prepared.Errors);
        var unconfigured = await RunWorkerAsync(tenant, "--audit-status", "--Audit:RequireCheckpoints", "true");
        Assert.Equal(2, unconfigured.ExitCode);

        Assert.Equal(0, (await CheckpointCommandAsync(tenant, "--queue-audit")).ExitCode);
        await RunScheduledJobAsync(tenant, "healthy", useCheckpoints: true);
        await using var external = new NpgsqlConnection(database.AuditCheckpointConnectionString);
        await external.OpenAsync();
        await using var anchor = new NpgsqlCommand("SELECT max(sequence) FROM audit_checkpoint.anchors WHERE target = @tenant", external);
        anchor.Parameters.AddWithValue("tenant", tenant);
        Assert.Equal(1L, await anchor.ExecuteScalarAsync());
        await using (var denied = new NpgsqlCommand("DELETE FROM audit_checkpoint.anchors WHERE target = @tenant", external))
        {
            denied.Parameters.AddWithValue("tenant", tenant);
            var error = await Assert.ThrowsAsync<PostgresException>(() => denied.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        await using (var context = Context(tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE komunidad.associations SET name = 'New synthetic name' WHERE tenant_id = {tenant}");
            await transaction.CommitAsync();
        }
        Assert.Equal(0, (await CheckpointCommandAsync(tenant, "--verify-audit", tenant.ToString())).ExitCode);
        Assert.Equal(1L, await anchor.ExecuteScalarAsync());

        await using (var owner = Context(tenant, connectionString: database.MigratorConnectionString))
        await using (var transaction = await owner.Database.BeginTransactionAsync())
        {
            // Simulate a privileged restore followed by a self-consistent reconstruction of the first event.
            await owner.Database.ExecuteSqlRawAsync("""
                ALTER TABLE komunidad.audit_events DISABLE TRIGGER audit_immutable;
                DELETE FROM komunidad.audit_events WHERE sequence > 1;
                UPDATE komunidad.audit_events SET payload = jsonb_set(payload::jsonb, ARRAY['action'], '"association.rewritten"')::text;
                UPDATE komunidad.audit_events SET hash = encode(sha256(convert_to(previous_hash || payload, 'UTF8')), 'hex');
                UPDATE komunidad.audit_heads AS heads SET sequence = 1, hash = events.hash
                    FROM komunidad.audit_events AS events WHERE heads.tenant_id = events.tenant_id;
                ALTER TABLE komunidad.audit_events ENABLE TRIGGER audit_immutable;
                """);
            await transaction.CommitAsync();
        }
        Assert.Equal(0, (await RunWorkerAsync(tenant, "--verify-audit", tenant.ToString())).ExitCode);
        var rewritten = await CheckpointCommandAsync(tenant, "--verify-audit", tenant.ToString());
        Assert.Equal(1, rewritten.ExitCode);
        Assert.Contains("Tenant audit valid: False", rewritten.Output);
        Assert.Equal(0, (await CheckpointCommandAsync(tenant, "--queue-audit")).ExitCode);
        await RunScheduledJobAsync(tenant, "invalid", useCheckpoints: true);
        Assert.Equal(1L, await anchor.ExecuteScalarAsync());

        await using (var context = Context(tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM komunidad.associations WHERE tenant_id = {tenant}");
            await transaction.CommitAsync();
        }
        var status = await CheckpointCommandAsync(null, "--audit-status");
        Assert.Contains($"target={tenant:D} status=invalid", status.Output);

        await using var identity = IdentityContext();
        var verifier = new AuditVerifier(Options(), identity);
        var security = await verifier.VerifySecurityCheckpointAsync(null, CancellationToken.None);
        Assert.True(security.IsValid);
        var truncated = await verifier.VerifySecurityCheckpointAsync(new AuditAnchor(security.EventsChecked + 1, security.LastHash),
            CancellationToken.None);
        Assert.False(truncated.IsValid);
    }

    [Fact]
    [Trait("Operation", "BackupRestore")]
    public async Task RestoredBackupsAcceptCurrentHistoryAndRejectHistoryOlderThanTheCheckpoints()
    {
        var tenant = await SeedAsync();
        await database.PrepareAuditCheckpointDatabaseAsync();
        await database.PrepareAuditSchedulerDatabaseAsync();
        var prepared = await RunWorkerAsync(tenant, "--prepare-audit-scheduler");
        Assert.True(prepared.ExitCode == 0, prepared.Errors);

        var directory = Directory.CreateTempSubdirectory("komunidad-restore-");
        var olderArchive = database.ArchivePath(directory, "older.dump");
        var currentArchive = database.ArchivePath(directory, "current.dump");
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            await database.BackupApplicationAsync(olderArchive, deadline.Token);
            await using (var source = Context(tenant))
            await using (var transaction = await source.Database.BeginTransactionAsync(deadline.Token))
            {
                await source.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE komunidad.associations SET name = 'Association after backup' WHERE tenant_id = {tenant}
                    """, deadline.Token);
                await transaction.CommitAsync(deadline.Token);
            }
            await using (var identity = IdentityContext())
            {
                await new SecurityEventWriter(identity, new AuditContext()).RecordAsync("auth.login_failed", null, tenant, deadline.Token);
            }
            Assert.Equal(0, (await CheckpointCommandAsync(tenant, "--queue-audit")).ExitCode);
            await RunScheduledJobAsync(tenant, "healthy", useCheckpoints: true);
            await database.BackupApplicationAsync(currentArchive, deadline.Token);

            var current = await database.RestoreApplicationAsync(currentArchive, deadline.Token);
            var currentResult = await VerifyRestoredAsync(current, useCheckpoints: true);
            Assert.True(currentResult.ExitCode == 0, currentResult.Errors + currentResult.Output);
            Assert.Contains("Tenant audit valid: True; events checked: 2; security audit valid: True", currentResult.Output);
            await using (var runtime = new NpgsqlConnection(current))
            {
                await runtime.OpenAsync(deadline.Token);
                await using var unscoped = new NpgsqlCommand("SELECT count(*) FROM komunidad.associations", runtime);
                Assert.Equal(0L, await unscoped.ExecuteScalarAsync(deadline.Token));
            }

            var older = await database.RestoreApplicationAsync(olderArchive, deadline.Token);
            var internallyValid = await VerifyRestoredAsync(older, useCheckpoints: false);
            Assert.True(internallyValid.ExitCode == 0, internallyValid.Errors + internallyValid.Output);
            var anchored = await VerifyRestoredAsync(older, useCheckpoints: true);
            Assert.Equal(1, anchored.ExitCode);
            Assert.Contains("Tenant audit valid: False; events checked: 1; security audit valid: False", anchored.Output);
        }
        finally
        {
            foreach (var file in directory.EnumerateFiles()) { file.Delete(); }
            directory.Delete();
        }

        Task<(int ExitCode, string Output, string Errors)> VerifyRestoredAsync(string connection, bool useCheckpoints)
        {
            var start = WorkerStart(tenant, ["--verify-audit", tenant.ToString("D")], useCheckpoints);
            start.Environment["ConnectionStrings__Komunidad"] = connection;
            return RunWorkerAsync(start);
        }
    }

    [Fact]
    public async Task AuditWebhookDeliversStatusTestAndIntegritySignals()
    {
        var tenant = await SeedAsync();
        const string token = "synthetic-loopback-token";
        var received = Channel.CreateUnbounded<(JsonElement Body, string Authorization)>();
        var replyCode = 204;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = builder.Build();
        receiver.MapPost("/alerts", async (HttpContext context) =>
        {
            using var body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            await received.Writer.WriteAsync((body.RootElement.Clone(), context.Request.Headers.Authorization.ToString()));
            return Results.StatusCode(Volatile.Read(ref replyCode));
        });
        await receiver.StartAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        var testAlert = AlertProcess("--test-audit-alert");
        testAlert.Environment.Remove("ConnectionStrings__Komunidad");
        Assert.Equal(0, (await RunWorkerAsync(testAlert)).ExitCode);
        await ReadAlertAsync("audit.test", "test");

        Assert.Equal(1, (await RunWorkerAsync(AlertProcess("--audit-status"))).ExitCode);
        var unhealthy = await ReadAlertAsync("audit.status", "unhealthy");
        Assert.True(unhealthy.GetProperty("counts").GetProperty("missing").GetInt32() > 0);
        Assert.False(unhealthy.TryGetProperty("target", out _));

        var statusWithoutDatabase = AlertProcess("--audit-status");
        statusWithoutDatabase.Environment.Remove("ConnectionStrings__Komunidad");
        Assert.Equal(2, (await RunWorkerAsync(statusWithoutDatabase)).ExitCode);
        await ReadAlertAsync("audit.status", "check_failed");

        var history = new AuditVerificationHistory(database.AppConnectionString);
        await history.RecordAsync(tenant, "valid", 1, null, deadline.Token);
        await history.RecordAsync(Guid.Empty, "valid", null, null, deadline.Token);
        Assert.Equal(0, (await RunWorkerAsync(AlertProcess("--audit-status"))).ExitCode);
        await ReadAlertAsync("audit.status", "healthy");

        Volatile.Write(ref replyCode, 503);
        var deliveryFailure = await RunWorkerAsync(AlertProcess("--audit-status"));
        Assert.Equal(2, deliveryFailure.ExitCode);
        Assert.Contains("Could not deliver", deliveryFailure.Errors);
        await ReadAlertAsync("audit.status", "healthy");
        Volatile.Write(ref replyCode, 204);

        await database.PrepareAuditSchedulerDatabaseAsync();
        Assert.Equal(0, (await RunWorkerAsync(tenant, "--prepare-audit-scheduler")).ExitCode);
        await CorruptTenantAsync(tenant);
        var queued = await RunWorkerAsync(tenant, "--queue-audit");
        Assert.True(queued.ExitCode == 0, queued.Errors);
        var jobId = long.Parse(queued.Output.Trim().Split(' ')[^1].TrimEnd('.'), System.Globalization.CultureInfo.InvariantCulture);
        using var worker = Process.Start(AlertProcess())!;
        var output = worker.StandardOutput.ReadToEndAsync();
        var errors = worker.StandardError.ReadToEndAsync();
        try
        {
            var integrity = await ReadAlertAsync("audit.integrity_failure", "invalid");
            Assert.Equal(tenant.ToString("D"), integrity.GetProperty("target").GetString());
            Assert.Equal(1L, integrity.GetProperty("sequence").GetInt64());

            // Let Hangfire release the distributed job lock before stopping this test worker.
            await using var scheduler = new NpgsqlConnection(database.AuditSchedulerConnectionString);
            await scheduler.OpenAsync(deadline.Token);
            await using var state = new NpgsqlCommand("SELECT statename FROM hangfire.job WHERE id = @jobId", scheduler);
            state.Parameters.AddWithValue("jobId", jobId);
            while (await state.ExecuteScalarAsync(deadline.Token) is not "Succeeded")
            {
                Assert.False(worker.HasExited);
                await Task.Delay(200, deadline.Token);
            }
        }
        finally
        {
            if (!worker.HasExited) { worker.Kill(entireProcessTree: true); }
            await worker.WaitForExitAsync();
        }
        Assert.Contains("Audit integrity verification failed", await output + await errors);

        ProcessStartInfo AlertProcess(params string[] args)
        {
            var start = WorkerStart(tenant, args);
            start.Environment["AuditAlerts__WebhookUrl"] = receiver.Urls.Single() + "/alerts";
            start.Environment["AuditAlerts__Source"] = "integration-drill";
            start.Environment["AuditAlerts__BearerToken"] = token;
            return start;
        }

        async Task<JsonElement> ReadAlertAsync(string type, string state)
        {
            var (body, authorization) = await received.Reader.ReadAsync(deadline.Token);
            Assert.Equal("Bearer " + token, authorization);
            Assert.Equal(type, body.GetProperty("type").GetString());
            Assert.Equal(state, body.GetProperty("state").GetString());
            Assert.Equal("integration-drill", body.GetProperty("source").GetString());
            return body;
        }
    }

    private async Task RunScheduledJobAsync(Guid tenant, string expectedStatus, bool useCheckpoints = false)
    {
        var history = new AuditVerificationHistory(database.AppConnectionString);
        using var process = Process.Start(WorkerStart(tenant, [], useCheckpoints))!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            while (!process.HasExited && !deadline.IsCancellationRequested)
            {
                var rows = await history.ReadStatusAsync([tenant, Guid.Empty], CancellationToken.None);
                if (rows[0].Status == expectedStatus && rows[1].Status == "healthy" &&
                    rows[1].FinishedAt >= rows[0].FinishedAt) { return; }
                await Task.Delay(250);
            }
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); }
            await process.WaitForExitAsync();
        }
        Assert.Fail($"Worker did not persist {expectedStatus}.{Environment.NewLine}{await output}{Environment.NewLine}{await errors}");
    }

    private async Task CorruptTenantAsync(Guid tenant)
    {
        await using (var owner = Context(tenant, connectionString: database.MigratorConnectionString))
        await using (var transaction = await owner.Database.BeginTransactionAsync())
        {
            await owner.Database.ExecuteSqlRawAsync("ALTER TABLE komunidad.audit_events DISABLE TRIGGER audit_immutable");
            await owner.Database.ExecuteSqlRawAsync("UPDATE komunidad.audit_events SET hash = repeat('f', 64)");
            await owner.Database.ExecuteSqlRawAsync("ALTER TABLE komunidad.audit_events ENABLE TRIGGER audit_immutable");
            await transaction.CommitAsync();
        }
    }

    private ProcessStartInfo WorkerStart(Guid? tenant, string[] arguments, bool useCheckpoints = false)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "KomunidadPH.sln")))
        {
            root = root.Parent ?? throw new InvalidOperationException("Cannot find repository root.");
        }
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var worker = Path.Combine(root.FullName, "src", "Komunidad.Worker", "bin", configuration, "net10.0", "Komunidad.Worker.dll");
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = root.FullName
        };
        start.ArgumentList.Add(worker);
        foreach (var argument in arguments) { start.ArgumentList.Add(argument); }
        start.Environment["ConnectionStrings__Komunidad"] = database.AppConnectionString;
        start.Environment["ConnectionStrings__AuditScheduler"] = database.AuditSchedulerConnectionString;
        start.Environment.Remove("ConnectionStrings__AuditCheckpoints");
        start.Environment.Remove("Audit__RequireCheckpoints");
        start.Environment.Remove("AuditAlerts__WebhookUrl");
        start.Environment.Remove("AuditAlerts__Source");
        start.Environment.Remove("AuditAlerts__BearerToken");
        if (useCheckpoints)
        {
            start.Environment["ConnectionStrings__AuditCheckpoints"] = database.AuditCheckpointConnectionString;
            start.Environment["Audit__RequireCheckpoints"] = "true";
        }
        if (arguments is ["--audit-status"]) { start.Environment.Remove("ConnectionStrings__AuditScheduler"); }
        if (arguments is ["--prepare-audit-scheduler"]) { start.Environment.Remove("ConnectionStrings__Komunidad"); }
        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("Audit__TenantIds__", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(key);
        }
        if (tenant is { } explicitTenant) { start.Environment["Audit__TenantIds__0"] = explicitTenant.ToString("D"); }
        start.Environment.Remove("KOMUNIDAD_MIGRATOR_CONNECTION");
        return start;
    }

    private Task<(int ExitCode, string Output, string Errors)> RunWorkerAsync(Guid? tenant, params string[] arguments)
        => RunWorkerAsync(WorkerStart(tenant, arguments));

    private Task<(int ExitCode, string Output, string Errors)> CheckpointCommandAsync(Guid? tenant, params string[] arguments)
        => RunWorkerAsync(WorkerStart(tenant, arguments, useCheckpoints: true));

    private static async Task<(int ExitCode, string Output, string Errors)> RunWorkerAsync(ProcessStartInfo start)
    {
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var errors = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            return (process.ExitCode, await output, await errors);
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); }
        }
    }
}
