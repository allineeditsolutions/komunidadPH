using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class PrivacyAcknowledgments(KomunidadDbContext database, TimeProvider clock)
{
    public async Task<bool> HasCurrentAsync(Guid userId, PrivacyNotice notice, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await HasCurrentInTransactionAsync(userId, notice, cancellationToken);
    }

    internal Task<bool> HasCurrentInTransactionAsync(Guid userId, PrivacyNotice notice, CancellationToken cancellationToken)
    {
        var tenantId = RequireTenant();
        return database.PrivacyAcknowledgments.AnyAsync(x => x.TenantId == tenantId && x.UserId == userId &&
            x.NoticeVersion == notice.Version && x.NoticeHash == notice.Hash, cancellationToken);
    }

    public async Task RecordAsync(Guid userId, bool completedMfa, PrivacyNotice notice, CancellationToken cancellationToken)
    {
        var tenantId = RequireTenant();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        var now = clock.GetUtcNow();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, userId, now, cancellationToken);
        if (!roles.Any(x => RolePermissions.Grants(x, RolePermissions.PrivacyAcknowledge)) ||
            (!completedMfa && roles.Any(RolePermissions.RequiresMfa)))
        {
            throw new AdministrationException("tenant.access_denied", AdministrationError.Forbidden);
        }

        // A retry must preserve the original timestamp and produce no second audit event.
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO komunidad.privacy_acknowledgments (tenant_id, user_id, notice_version, notice_hash, accepted_at)
            VALUES ({tenantId}, {userId}, {notice.Version}, {notice.Hash}, {now})
            ON CONFLICT (tenant_id, user_id, notice_version) DO NOTHING
            """, cancellationToken);
        if (!await database.PrivacyAcknowledgments.AnyAsync(x => x.UserId == userId &&
                x.NoticeVersion == notice.Version && x.NoticeHash == notice.Hash, cancellationToken))
        {
            throw new AdministrationException("privacy.version_conflict", AdministrationError.Conflict);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private Guid RequireTenant() => database.CurrentTenantId
        ?? throw new InvalidOperationException("A verified association is required.");
}
