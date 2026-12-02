using System.Data.Common;
using Komunidad.Application.Tenancy;
using Komunidad.Application.Audit;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Komunidad.Infrastructure.Persistence;

internal sealed class TenantTransactionInterceptor(TenantScope scope, AuditContext audit) : DbTransactionInterceptor
{
    public override DbTransaction TransactionStarted(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        using var command = CreateCommand(result);
        command.ExecuteNonQuery();
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(result);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return result;
    }

    // Adopted external transactions must receive exactly the same tenant context.
    public override DbTransaction TransactionUsed(
        DbConnection connection, TransactionEventData eventData, DbTransaction result)
    {
        using var command = CreateCommand(result);
        command.ExecuteNonQuery();
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection, TransactionEventData eventData, DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(result);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return result;
    }

    private DbCommand CreateCommand(DbTransaction transaction)
    {
        var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT set_config('app.tenant_id', @tenant_id, true),
                   set_config('app.actor_id', @actor_id, true),
                   set_config('app.request_id', @request_id, true)
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant_id";
        parameter.Value = scope.TenantId?.ToString() ?? string.Empty;
        command.Parameters.Add(parameter);
        var actor = command.CreateParameter();
        actor.ParameterName = "actor_id";
        actor.Value = audit.ActorId?.ToString() ?? string.Empty;
        command.Parameters.Add(actor);
        var request = command.CreateParameter();
        request.ParameterName = "request_id";
        request.Value = audit.RequestId?.ToString() ?? string.Empty;
        command.Parameters.Add(request);
        return command;
    }
}
