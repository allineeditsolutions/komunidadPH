using Komunidad.Application.Audit;
using Komunidad.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Audit;

public sealed class SecurityEventWriter(IdentityStoreDbContext database, AuditContext audit) : ISecurityEventWriter
{
    public async Task RecordAsync(string action, Guid? actorId, Guid? candidateTenantId, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is not null)
        {
            await AppendAsync(action, actorId, candidateTenantId, cancellationToken);
            return;
        }
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AppendAsync(action, actorId, candidateTenantId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private Task AppendAsync(string action, Guid? actorId, Guid? tenantId, CancellationToken cancellationToken)
        => database.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT identity.record_security_event({action}::text, {actorId}::uuid, {tenantId}::uuid, {audit.RequestId}::uuid)
            """, cancellationToken);
}
