using Komunidad.Application.Audit;
using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Audit;

public sealed class TenantAccessRecorder(DbContextOptions<KomunidadDbContext> options, AuditContext audit) : ITenantAccessRecorder
{
    public async Task RecordAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        await using var database = new KomunidadDbContext(options, new TenantScope(tenantId), audit);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlRawAsync("SELECT komunidad.record_tenant_access()", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
