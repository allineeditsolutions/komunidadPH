using Komunidad.Application.Audit;
using Npgsql;

namespace Komunidad.Infrastructure.Audit;

public sealed class AuditCheckpointStore(string connectionString)
{
    public async Task<IReadOnlyList<Guid>> ListAssociationIdsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT DISTINCT target FROM audit_checkpoint.anchors WHERE target <> @security ORDER BY target", connection);
        command.Parameters.AddWithValue("security", Guid.Empty);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var targets = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken)) { targets.Add(reader.GetGuid(0)); }
        return targets;
    }

    public async Task<AuditVerification> VerifyAsync(Guid target, bool publish,
        Func<AuditAnchor?, CancellationToken, Task<AuditVerification>> verify, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (publish)
        {
            // Serialize reading, verifying, and advancing a target across worker replicas.
            await using var claim = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(hashtextextended(CAST(@target AS text), 0))", connection, transaction);
            claim.Parameters.AddWithValue("target", target);
            await claim.ExecuteNonQueryAsync(cancellationToken);
        }

        AuditAnchor? anchor = null;
        await using (var latest = new NpgsqlCommand("""
            SELECT sequence, hash FROM audit_checkpoint.anchors WHERE target = @target
            ORDER BY sequence DESC LIMIT 1
            """, connection, transaction))
        {
            latest.Parameters.AddWithValue("target", target);
            await using var reader = await latest.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) { anchor = new AuditAnchor(reader.GetInt64(0), reader.GetString(1)); }
        }

        var result = await verify(anchor, cancellationToken);
        if (publish && result.IsValid && (anchor is null || result.EventsChecked > anchor.Sequence))
        {
            await using var append = new NpgsqlCommand("""
                INSERT INTO audit_checkpoint.anchors (target, sequence, hash) VALUES (@target, @sequence, @hash)
                """, connection, transaction);
            append.Parameters.AddWithValue("target", target);
            append.Parameters.AddWithValue("sequence", result.EventsChecked);
            append.Parameters.AddWithValue("hash", result.LastHash);
            await append.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
