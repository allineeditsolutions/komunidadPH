using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Komunidad.Infrastructure.Identity;

public sealed class IdentityDesignTimeFactory : IDesignTimeDbContextFactory<IdentityStoreDbContext>
{
    public IdentityStoreDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("KOMUNIDAD_MIGRATOR_CONNECTION")
            ?? throw new InvalidOperationException("Set KOMUNIDAD_MIGRATOR_CONNECTION for migrations.");
        return new IdentityStoreDbContext(new DbContextOptionsBuilder<IdentityStoreDbContext>()
            .UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "identity"))
            .Options);
    }
}
