using System.Data;
using Komunidad.Application.Audit;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Audit;
using Komunidad.Infrastructure.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Audit;

public sealed class AuditVerifier(
    DbContextOptions<KomunidadDbContext> options, IdentityStoreDbContext identity) : IAuditVerifier
{
    public async Task<AuditVerification> VerifyTenantAsync(Guid tenantId, CancellationToken cancellationToken, AuditAnchor? anchor = null)
    {
        await using var database = new KomunidadDbContext(options, new TenantScope(tenantId));
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        long checkedCount = 0;
        var previous = AuditHash.Genesis;
        await foreach (var row in database.AuditEvents.AsNoTracking().OrderBy(x => x.Sequence)
                           .AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            if (row.Sequence != checkedCount + 1 || row.PreviousHash != previous ||
                !AuditHash.MatchesEnvelope(row) || AuditHash.Compute(previous, row.Payload) != row.Hash)
            {
                return new AuditVerification(false, checkedCount, previous, row.Sequence);
            }
            if (anchor?.Sequence == row.Sequence && anchor.Hash != row.Hash)
            {
                return new AuditVerification(false, checkedCount, previous, row.Sequence);
            }
            checkedCount++;
            previous = row.Hash;
        }
        if (anchor is not null && checkedCount < anchor.Sequence)
        {
            return new AuditVerification(false, checkedCount, previous, checkedCount + 1);
        }
        var head = await database.AuditHeads.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var valid = head is null ? checkedCount == 0 : head.Sequence == checkedCount && head.Hash == previous;
        return new AuditVerification(valid, checkedCount, previous, valid ? null : checkedCount + 1);
    }

    public async Task<bool> VerifySecurityAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await identity.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        return await identity.Database.SqlQuery<bool>($"SELECT identity.verify_security_chain() AS \"Value\"")
            .SingleAsync(cancellationToken);
    }

    public async Task<AuditVerification> VerifySecurityCheckpointAsync(AuditAnchor? anchor, CancellationToken cancellationToken)
    {
        await using var transaction = await identity.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        return await identity.Database.SqlQuery<AuditVerification>($"""
            SELECT is_valid AS "IsValid", events_checked AS "EventsChecked", last_hash AS "LastHash",
                invalid_sequence AS "InvalidSequence"
            FROM identity.verify_security_checkpoint({anchor?.Sequence ?? 0}, {anchor?.Hash ?? AuditHash.Genesis})
            """).SingleAsync(cancellationToken);
    }
}
