using Komunidad.Application.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Komunidad.Infrastructure.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<KomunidadDbContext>
{
    public KomunidadDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("KOMUNIDAD_MIGRATOR_CONNECTION")
            ?? throw new InvalidOperationException("Set KOMUNIDAD_MIGRATOR_CONNECTION for migration commands.");
        var options = new DbContextOptionsBuilder<KomunidadDbContext>()
            .UseNpgsql(connectionString, postgres =>
                postgres.MigrationsHistoryTable("__EFMigrationsHistory", "komunidad"))
            .Options;
        return new KomunidadDbContext(options, new TenantScope());
    }
}
