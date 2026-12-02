using Npgsql;
using NpgsqlTypes;

namespace Komunidad.Infrastructure.Audit;

public sealed record AuditRunStatus(Guid Target, string Status, DateTime? FinishedAt);

public sealed class AuditVerificationHistory(string connectionString)
{
    public async Task<IReadOnlyList<Guid>> ListAssociationIdsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT tenant_id FROM komunidad.audit_association_targets ORDER BY tenant_id", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken)) { ids.Add(reader.GetGuid(0)); }
        return ids;
    }

    public async Task RecordAsync(Guid target, string outcome, long? eventsChecked, long? invalidSequence,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO komunidad.audit_verification_runs (target, outcome, events_checked, invalid_sequence)
            VALUES (@target, @outcome, @events_checked, @invalid_sequence)
            """, connection);
        command.Parameters.AddWithValue("target", target);
        command.Parameters.AddWithValue("outcome", outcome);
        command.Parameters.AddWithValue("events_checked", NpgsqlDbType.Bigint, (object?)eventsChecked ?? DBNull.Value);
        command.Parameters.AddWithValue("invalid_sequence", NpgsqlDbType.Bigint, (object?)invalidSequence ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuditRunStatus>> ReadStatusAsync(Guid[] targets, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT targets.target, CASE
                WHEN latest.outcome IS NULL THEN 'missing'
                WHEN latest.outcome <> 'valid' THEN latest.outcome
                WHEN latest.finished_at < statement_timestamp() - interval '26 hours' THEN 'stale'
                ELSE 'healthy'
            END, latest.finished_at
            FROM unnest(@targets) WITH ORDINALITY AS targets(target, ordering)
            LEFT JOIN LATERAL (
                SELECT outcome, finished_at
                FROM komunidad.audit_verification_runs
                WHERE target = targets.target
                ORDER BY finished_at DESC, id DESC
                LIMIT 1
            ) AS latest ON true
            ORDER BY targets.ordering
            """, connection);
        command.Parameters.AddWithValue("targets", targets);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<AuditRunStatus>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new AuditRunStatus(reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetDateTime(2)));
        }
        return result;
    }
}
