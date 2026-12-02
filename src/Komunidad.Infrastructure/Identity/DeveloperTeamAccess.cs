using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

internal static class DeveloperTeamAccess
{
    internal static Task<DateTimeOffset?> TermAsync(KomunidadDbContext scope, Guid leader, CancellationToken ct)
        => scope.Database.SqlQuery<DateTimeOffset?>($"""
            SELECT komunidad.developer_team_term({leader}) AS "Value"
            """).SingleAsync(ct);
}
