using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Komunidad.IntegrationTests;

[Collection("PostgreSQL")]
public sealed class TenantIsolationTests(PostgresFixture database)
{
    private async Task<Guid> SeedAsync()
    {
        var tenantId = Guid.NewGuid();
        await using var context = database.CreateContext(tenantId);
        await using var transaction = await context.Database.BeginTransactionAsync();
        context.Associations.Add(new Association(tenantId, "Synthetic HOA", AssociationType.Hoa));
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return tenantId;
    }

    [Fact]
    public async Task QueryFiltersAndRlsBothExcludeOtherTenants()
    {
        var tenantA = await SeedAsync();
        var tenantB = await SeedAsync();
        await using var context = database.CreateContext(tenantA);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(tenantA, (await context.Associations.SingleAsync()).TenantId);
        Assert.Equal(tenantA, (await context.Associations.IgnoreQueryFilters().SingleAsync()).TenantId);
        Assert.Null(await context.Associations.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.TenantId == tenantB));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task MissingContextFailsClosedEvenWhenFiltersAreBypassed()
    {
        await SeedAsync();
        await using var context = database.CreateContext(null);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Empty(await context.Associations.ToListAsync());
        Assert.Empty(await context.Associations.IgnoreQueryFilters().ToListAsync());
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO komunidad.associations (tenant_id, name, association_type)
            VALUES ({Guid.NewGuid()}, 'Synthetic', 'Hoa')
            """));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task RlsRejectsCrossTenantInsertAndTenantReassignment()
    {
        var tenantA = await SeedAsync();
        var tenantB = Guid.NewGuid();
        await using (var context = database.CreateContext(tenantA))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO komunidad.associations (tenant_id, name, association_type)
                VALUES ({tenantB}, 'Other tenant', 'Hoa')
                """));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        await using var updateContext = database.CreateContext(tenantA);
        await using var updateTransaction = await updateContext.Database.BeginTransactionAsync();
        var updateError = await Assert.ThrowsAsync<PostgresException>(() => updateContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE komunidad.associations SET tenant_id = {tenantB} WHERE tenant_id = {tenantA}
            """));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, updateError.SqlState);
    }

    [Fact]
    public async Task OtherTenantUpdatesAndDeletesAffectZeroRows()
    {
        var tenantB = await SeedAsync();
        await using var context = database.CreateContext(Guid.NewGuid());
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(0, await context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE komunidad.associations SET name = 'Tampered' WHERE tenant_id = {tenantB}
            """));
        Assert.Equal(0, await context.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM komunidad.associations WHERE tenant_id = {tenantB}
            """));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransactionContextDoesNotLeakOnConnectionReuse(bool commit)
    {
        var tenantA = await SeedAsync();
        await using (var context = database.CreateContext(tenantA))
        {
            await context.Database.OpenConnectionAsync();
            await using var transaction = await context.Database.BeginTransactionAsync();
            Assert.Single(await context.Associations.IgnoreQueryFilters().ToListAsync());
            if (commit) { await transaction.CommitAsync(); }
            else { await transaction.RollbackAsync(); }
            // Same still-open connection after transaction completion.
            Assert.Empty(await context.Associations.IgnoreQueryFilters().ToListAsync());
        }

        // MaxPoolSize=1 forces reuse of the physical connection for the next scope.
        await using var unscoped = database.CreateContext(null);
        Assert.Empty(await unscoped.Associations.IgnoreQueryFilters().ToListAsync());
        await using var emptyTransaction = await unscoped.Database.BeginTransactionAsync();
        Assert.Empty(await unscoped.Associations.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task PooledConnectionSwitchesToNewTenant()
    {
        var tenantA = await SeedAsync();
        var tenantB = await SeedAsync();
        foreach (var tenant in new[] { tenantA, tenantB, tenantA })
        {
            await using var context = database.CreateContext(tenant);
            await using var transaction = await context.Database.BeginTransactionAsync();
            Assert.Equal(tenant, (await context.Associations.IgnoreQueryFilters().SingleAsync()).TenantId);
            await transaction.CommitAsync();
        }
    }

    [Fact]
    public async Task ApplicationRejectsUnscopedAndCrossTenantSaves()
    {
        await using var missingTenant = database.CreateContext(null);
        missingTenant.Associations.Add(new Association(Guid.NewGuid(), "Synthetic", AssociationType.Hoa));
        await Assert.ThrowsAsync<InvalidOperationException>(() => missingTenant.SaveChangesAsync());
        await using var context = database.CreateContext(Guid.NewGuid());
        context.Associations.Add(new Association(Guid.NewGuid(), "Other tenant", AssociationType.Hoa));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        await using var transaction = await context.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task RuntimeCannotDisableRlsTruncateOrReadMigrationHistory()
    {
        foreach (var sql in new[]
                 {
                     "ALTER TABLE komunidad.associations DISABLE ROW LEVEL SECURITY",
                     "TRUNCATE komunidad.associations",
                     "SELECT * FROM komunidad.\"__EFMigrationsHistory\"",
                     "SET ROLE komunidad_migrator",
                     "CREATE TABLE komunidad.unauthorized (id integer)"
                 })
        {
            await using var context = database.CreateContext(null);
            var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    [Fact]
    public async Task OwnerIsAlsoSubjectToForcedRls()
    {
        var tenant = await SeedAsync();
        await using var context = database.CreateContext(null, database.MigratorConnectionString);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Empty(await context.Associations.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task SynchronousTransactionsAlsoSetAndClearContext()
    {
        var tenant = await SeedAsync();
        using var context = database.CreateContext(tenant);
        context.Database.OpenConnection();
        using var transaction = context.Database.BeginTransaction();
        Assert.Equal(tenant, context.Associations.IgnoreQueryFilters().Single().TenantId);
        transaction.Commit();
        Assert.Empty(context.Associations.IgnoreQueryFilters().ToList());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdoptedTransactionsReceiveTenantContext(bool asynchronous)
    {
        var tenant = await SeedAsync();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var context = database.CreateContext(tenant);
        context.Database.SetDbConnection(connection);
        if (asynchronous) { await context.Database.UseTransactionAsync(transaction); }
        else { context.Database.UseTransaction(transaction); }
        Assert.Equal(tenant, (await context.Associations.IgnoreQueryFilters().SingleAsync()).TenantId);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task RolledBackWritesDoNotPersistAndReadsRequireTransactions()
    {
        var tenant = Guid.NewGuid();
        await using (var context = database.CreateContext(tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            context.Associations.Add(new Association(tenant, "Rolled back", AssociationType.Hoa));
            await context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        await using var reader = database.CreateContext(tenant);
        Assert.Empty(await reader.Associations.IgnoreQueryFilters().ToListAsync());
        await using var readTransaction = await reader.Database.BeginTransactionAsync();
        Assert.Empty(await reader.Associations.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public void EmptyTenantIdentifierIsRejected()
        => Assert.Throws<ArgumentException>(() => new TenantScope(Guid.Empty));
}
