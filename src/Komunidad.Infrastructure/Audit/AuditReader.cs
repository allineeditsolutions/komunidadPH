using System.Text.Json;
using System.Data;
using Komunidad.Application.Audit;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Audit;

public sealed class AuditReader(KomunidadDbContext database) : IAuditReader
{
    public async Task<AuditPage> ReadAsync(long after, int limit, CancellationToken cancellationToken, long? through = null)
    {
        if (after < 0 || limit is < 1 or > 100 || through < after) { throw new ArgumentOutOfRangeException(nameof(limit)); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var currentHead = await database.AuditHeads.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var upperBound = Math.Min(through ?? long.MaxValue, currentHead?.Sequence ?? 0);
        var rows = await database.AuditEvents.AsNoTracking().Where(x => x.Sequence > after && x.Sequence <= upperBound)
            .OrderBy(x => x.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
        var items = rows.Take(limit).Select(x =>
            new AuditItem(x.Sequence, JsonSerializer.Deserialize<JsonElement>(x.Payload), x.PreviousHash, x.Hash, x.Payload)).ToList();
        return new AuditPage(items, rows.Count > limit ? items[^1].Sequence : null, upperBound);
    }
}
