using Komunidad.Application.Audit;
using Komunidad.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

public sealed class SandboxPaymentIntake(DbContextOptions<KomunidadDbContext> options, AuditContext audit)
{
    public async Task<string> RecordAsync(Guid association, Guid attempt, string session,
        string eventId, string payment, long total, CancellationToken ct)
    {
        await using var database = new KomunidadDbContext(options, new TenantScope(association),
            new AuditContext(RequestId: audit.RequestId));
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var result = await database.Database.SqlQuery<string>($"""
            SELECT komunidad.record_sandbox_payment({association}, {attempt}, {session}, {eventId}, {payment}, {total}) AS "Value"
            """).SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }
}
