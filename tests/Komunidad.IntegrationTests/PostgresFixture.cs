using System.Diagnostics;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.IntegrationTests;

[CollectionDefinition("PostgreSQL")]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>;

public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? container;
    public string AppConnectionString { get; private set; } = string.Empty;
    public string MigratorConnectionString { get; private set; } = string.Empty;
    public string AuditSchedulerConnectionString { get; private set; } = string.Empty;
    public string AuditCheckpointConnectionString { get; private set; } = string.Empty;
    public Guid PreDiscoveryAssociation { get; } = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        // This override MUST point to a fresh disposable cluster, never an existing database.
        var adminConnectionString = Environment.GetEnvironmentVariable("KOMUNIDAD_TEST_ADMIN_CONNECTION");
        if (string.IsNullOrWhiteSpace(adminConnectionString))
        {
            container = new PostgreSqlBuilder("postgres:18.3-alpine").Build();
            await container.StartAsync();
            adminConnectionString = container.GetConnectionString();
        }

        await using var admin = new NpgsqlConnection(adminConnectionString);
        await admin.OpenAsync();
        await using (var bootstrap = new NpgsqlCommand(
                         await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "bootstrap.sql")), admin))
        {
            await bootstrap.ExecuteNonQueryAsync();
        }

        var appPassword = Guid.NewGuid().ToString("N");
        var migratorPassword = Guid.NewGuid().ToString("N");
        // Values are generated hex, never user input. Passwords are not logged.
        await using (var passwords = new NpgsqlCommand($"""
            ALTER ROLE komunidad_app PASSWORD '{appPassword}';
            ALTER ROLE komunidad_migrator PASSWORD '{migratorPassword}';
            """, admin))
        {
            await passwords.ExecuteNonQueryAsync();
        }

        AppConnectionString = RoleConnection(adminConnectionString, "komunidad_app", appPassword);
        MigratorConnectionString = RoleConnection(adminConnectionString, "komunidad_migrator", migratorPassword);

        await using var identity = new IdentityStoreDbContext(new DbContextOptionsBuilder<IdentityStoreDbContext>()
            .UseNpgsql(MigratorConnectionString,
                postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "identity")).Options);
        await identity.Database.MigrateAsync();
        await using var migrator = CreateContext(null, MigratorConnectionString);
        await migrator.GetService<IMigrator>().MigrateAsync("20261125231000_AuditVerificationRuns");
        await using (var previous = CreateContext(PreDiscoveryAssociation))
        await using (var transaction = await previous.Database.BeginTransactionAsync())
        {
            previous.Associations.Add(new Association(PreDiscoveryAssociation, "Association provisioned before discovery", AssociationType.Hoa));
            await previous.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await migrator.Database.MigrateAsync();
    }

    public KomunidadDbContext CreateContext(Guid? tenantId, string? connectionString = null)
    {
        var options = new DbContextOptionsBuilder<KomunidadDbContext>()
            .UseNpgsql(connectionString ?? AppConnectionString,
                postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "komunidad"))
            .Options;
        return new KomunidadDbContext(options, new TenantScope(tenantId));
    }

    public async Task PrepareAuditSchedulerDatabaseAsync()
    {
        if (AuditSchedulerConnectionString.Length > 0) { return; }
        var adminConnectionString = container?.GetConnectionString() ??
            Environment.GetEnvironmentVariable("KOMUNIDAD_TEST_ADMIN_CONNECTION")!;
        await using var admin = new NpgsqlConnection(adminConnectionString);
        await admin.OpenAsync();
        var schedulerPassword = Guid.NewGuid().ToString("N");
        await using (var role = new NpgsqlCommand($"""
            CREATE ROLE komunidad_test_scheduler LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD '{schedulerPassword}';
            """, admin))
        {
            await role.ExecuteNonQueryAsync();
        }
        await using (var database = new NpgsqlCommand("CREATE DATABASE komunidad_test_scheduler OWNER komunidad_test_scheduler", admin))
        {
            await database.ExecuteNonQueryAsync();
        }
        AuditSchedulerConnectionString = new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Database = "komunidad_test_scheduler", Username = "komunidad_test_scheduler", Password = schedulerPassword,
            MaxPoolSize = 20, Multiplexing = false
        }.ConnectionString;
    }

    public async Task PrepareAuditCheckpointDatabaseAsync()
    {
        if (AuditCheckpointConnectionString.Length > 0) { return; }
        var adminConnectionString = container?.GetConnectionString() ??
            Environment.GetEnvironmentVariable("KOMUNIDAD_TEST_ADMIN_CONNECTION")!;
        const string name = "komunidad_test_checkpoints";
        await using (var admin = new NpgsqlConnection(adminConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand("CREATE DATABASE komunidad_test_checkpoints", admin);
            await create.ExecuteNonQueryAsync();
        }
        var separate = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = name }.ConnectionString;
        await using var owner = new NpgsqlConnection(separate);
        await owner.OpenAsync();
        await using var schema = new NpgsqlCommand(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "audit-checkpoints.sql")), owner);
        await schema.ExecuteNonQueryAsync();
        var password = Guid.NewGuid().ToString("N");
        await using var role = new NpgsqlCommand($"ALTER ROLE komunidad_checkpoint_worker PASSWORD '{password}'", owner);
        await role.ExecuteNonQueryAsync();
        AuditCheckpointConnectionString = RoleConnection(separate, "komunidad_checkpoint_worker", password);
    }

    public async Task BackupApplicationAsync(string archive, CancellationToken cancellationToken)
    {
        var admin = TestAdministrator();
        await RunPostgresToolAsync("pg_dump", admin,
            ["--no-password", "--format=custom", "--file", archive, "--dbname", admin.Database!], cancellationToken);
    }

    public async Task<string> RestoreApplicationAsync(string archive, CancellationToken cancellationToken)
    {
        var admin = TestAdministrator();
        var databaseName = "restore_" + Guid.NewGuid().ToString("N");
        await using (var server = new NpgsqlConnection(admin.ConnectionString))
        {
            await server.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE {databaseName} TEMPLATE template0", server);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        await RunPostgresToolAsync("pg_restore", admin,
            ["--no-password", "--single-transaction", "--exit-on-error", "--dbname", databaseName, archive], cancellationToken);
        return new NpgsqlConnectionStringBuilder(AppConnectionString) { Database = databaseName }.ConnectionString;
    }

    public string ArchivePath(DirectoryInfo directory, string name)
        => container is null ? Path.Combine(directory.FullName, name) : "/tmp/" + directory.Name + "-" + name;

    private NpgsqlConnectionStringBuilder TestAdministrator() => new(container?.GetConnectionString() ??
        Environment.GetEnvironmentVariable("KOMUNIDAD_TEST_ADMIN_CONNECTION"));

    private async Task RunPostgresToolAsync(string tool, NpgsqlConnectionStringBuilder admin, string[] arguments,
        CancellationToken cancellationToken)
    {
        if (container is not null)
        {
            var result = await container.ExecAsync([tool, "--username", admin.Username!, .. arguments], cancellationToken);
            Assert.True(result.ExitCode == 0, $"{tool} failed ({result.ExitCode}): {result.Stderr}");
            return;
        }

        var bin = Environment.GetEnvironmentVariable("KOMUNIDAD_TEST_POSTGRES_BIN");
        var executable = OperatingSystem.IsWindows() ? tool + ".exe" : tool;
        var start = new ProcessStartInfo(string.IsNullOrWhiteSpace(bin) ? executable : Path.Combine(bin, executable))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) { start.ArgumentList.Add(argument); }
        start.Environment["PGHOST"] = admin.Host;
        start.Environment["PGPORT"] = admin.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment["PGUSER"] = admin.Username;
        start.Environment["PGPASSWORD"] = admin.Password;
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            Assert.True(process.ExitCode == 0, $"{tool} failed ({process.ExitCode}): {await errors}");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); }
        }
    }

    private static string RoleConnection(string adminConnection, string username, string password)
        => new NpgsqlConnectionStringBuilder(adminConnection)
        {
            Username = username,
            Password = password,
            Pooling = true,
            MaxPoolSize = 1,
            Multiplexing = false
        }.ConnectionString;

    public async Task DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }
}
