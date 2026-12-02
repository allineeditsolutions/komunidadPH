using System.Data;
using Komunidad.Application.Audit;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class PropertyPortfolioAdministration(DbContextOptions<KomunidadDbContext> options, AdministrationActor actor,
    AuditContext audit, TimeProvider clock, ITenantAccessRecorder accessEvents)
{
    public async Task<PropertyPortfolio> ReadAsync(PrivacyNotice? notice, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user || audit.ActorId != user) { throw Denied(); }
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        List<Guid> ids;
        await using (var directory = new KomunidadDbContext(options, new TenantScope(), audit))
        {
            await using var transaction = await directory.Database.BeginTransactionAsync(ct);
            ids = await directory.Database.SqlQuery<Guid>($"""SELECT komunidad.managed_association_ids() AS "Value" """)
                .ToListAsync(ct);
        }

        var rows = new List<PortfolioAssociation>();
        foreach (var id in ids)
        {
            await using var database = new KomunidadDbContext(options, new TenantScope(id), audit);
            await using (var access = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
            {
                var canRead = await AuthorizeAsync(database, user, now, notice, ct);
                if (canRead is null) { continue; }
                if (!canRead.Value)
                {
                    rows.Add(await ReadRowAsync(database, null, ct));
                    continue;
                }
            }

            await accessEvents.RecordAsync(id, ct);
            await using var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            if (await AuthorizeAsync(database, user, now, notice, ct) != true) { continue; }
            var metrics = await new UnitAccessAdministration(database, actor, clock, new SettingsResolver(database))
                .ReadPortfolioMetricsInTransactionAsync(now, today, ct);
            rows.Add(await ReadRowAsync(database, metrics, ct));
        }
        if (rows.Count == 0) { throw Denied(); }
        return new PropertyPortfolio(today, rows.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.TenantId).ToList());
    }

    private async Task<bool?> AuthorizeAsync(KomunidadDbContext database, Guid user, DateTimeOffset now,
        PrivacyNotice? notice, CancellationToken ct)
    {
        if (!(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct)).Contains(AssociationRole.PropertyManager)) { return null; }
        return notice is null || await new PrivacyAcknowledgments(database, clock).HasCurrentInTransactionAsync(user, notice, ct);
    }

    private static async Task<PortfolioAssociation> ReadRowAsync(KomunidadDbContext database, PortfolioMetrics? metrics, CancellationToken ct)
    {
        var association = await database.Associations.AsNoTracking().SingleAsync(ct);
        return new PortfolioAssociation(association.TenantId, association.Name, association.Type.ToString(), metrics);
    }

    private static AdministrationException Denied() => new("tenant.access_denied", AdministrationError.Forbidden);
}
