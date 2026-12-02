using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Komunidad.Api;

public sealed class DatabaseReadiness(string? connectionString) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) { return HealthCheckResult.Unhealthy(); }
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            // Test the runtime role and the schema needed by authenticated association requests.
            await using var command = new NpgsqlCommand("""
                SELECT current_user = 'komunidad_app'
                    AND EXISTS (SELECT 1 FROM pg_catalog.pg_roles
                                WHERE rolname = current_user AND NOT rolsuper AND NOT rolbypassrls)
                    AND has_table_privilege(current_user, 'identity."AspNetUsers"', 'SELECT')
                    AND has_table_privilege(current_user, 'komunidad.memberships', 'SELECT')
                    AND has_table_privilege(current_user, 'komunidad.setting_versions', 'SELECT')
                    AND has_function_privilege(current_user, 'komunidad.record_tenant_access()', 'EXECUTE')
                    AND EXISTS (SELECT 1 FROM pg_catalog.pg_class
                                WHERE oid = 'komunidad.associations'::regclass AND relrowsecurity AND relforcerowsecurity)
                    AND NOT EXISTS (SELECT 1 FROM komunidad.associations)
                """, connection) { CommandTimeout = 4 };
            return await command.ExecuteScalarAsync(cancellationToken) is true
                ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception error) when (error is NpgsqlException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            // Readiness is observable without exposing connection details or SQL exceptions.
            return HealthCheckResult.Unhealthy();
        }
    }
}
