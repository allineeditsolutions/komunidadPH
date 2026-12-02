using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komunidad.Infrastructure.Persistence;

public sealed class GateRetention(KomunidadDbContext database)
{
    public async Task<GateRetentionPreview> PreviewAsync(int days, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        try
        {
            return await database.Database.SqlQuery<GateRetentionPreview>(
                $"SELECT * FROM komunidad.preview_gate_retention({days})").SingleAsync(ct);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new AdministrationException("membership.access_denied", AdministrationError.Forbidden);
        }
    }

    public async Task<int> RunBatchAsync(CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var removed = await database.Database.SqlQuery<int>($"SELECT komunidad.run_gate_retention() AS \"Value\"").SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return removed;
    }
}
