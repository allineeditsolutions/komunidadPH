using System.Data;
using Komunidad.Application.Audit;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class DeveloperTeamAdministration(KomunidadDbContext database, DbContextOptions<KomunidadDbContext> options,
    AdministrationActor actor, AuditContext audit, TimeProvider clock, ITenantAccessRecorder accessEvents, InvitationService invitations)
{
    internal static readonly AssociationRole[] ProjectRoles = Enum.GetValues<AssociationRole>()
        .Where(role => RolePermissions.Grants(role, RolePermissions.DeveloperProjectsRead)).ToArray();

    public async Task<DeveloperTeamPortfolio> ReadAsync(PrivacyNotice? notice, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user || audit.ActorId != user) { throw Denied(); }
        var ids = await DeveloperProjectAdministration.ReadDirectoryAsync(database, ct);
        var now = clock.GetUtcNow();
        var lead = false;
        var results = new List<DeveloperTeamProject>();
        foreach (var id in ids)
        {
            await using var scope = new KomunidadDbContext(options, new TenantScope(id), audit);
            await using (var access = await scope.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
            {
                var roles = await AdministrationGuard.ActiveRolesAsync(scope, user, now, ct);
                if (!roles.Contains(AssociationRole.DeveloperRepresentative)) { continue; }
                lead = true;
                if (!await CanManageAsync(scope, user, now, ct)) { continue; }
                if (notice is not null &&
                    !await new PrivacyAcknowledgments(scope, clock).HasCurrentInTransactionAsync(user, notice, ct))
                {
                    var name = await scope.Associations.Select(row => row.Name).SingleAsync(ct);
                    results.Add(new DeveloperTeamProject(id, name, true, [], []));
                    continue;
                }
            }

            await accessEvents.RecordAsync(id, ct);
            await using var snapshot = await scope.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            if (!await CanManageAsync(scope, user, now, ct)) { continue; }
            var projectName = await scope.Associations.Select(row => row.Name).SingleAsync(ct);
            var memberships = await scope.Memberships.AsNoTracking().Where(member => ProjectRoles.Contains(member.Role)).ToListAsync(ct);
            var names = await ReadAccountNamesAsync(scope, memberships.Select(member => member.UserId).Distinct().ToArray(), ct);
            var assignments = memberships.Select(member => new DeveloperTeamAssignment(member.UserId, names[member.UserId],
                member.Role.ToString(), member.IsRevoked ? "Revoked" : member.EndsAt <= now ? "Expired" :
                    member.StartsAt > now ? "Scheduled" : "Active", member.EndsAt))
                .OrderBy(member => member.Username, StringComparer.OrdinalIgnoreCase).ThenBy(member => member.Role).ToList();
            results.Add(new DeveloperTeamProject(id, projectName, false, assignments,
                await invitations.ReadDeveloperPendingAsync(scope, now, ct)));
        }
        if (!lead) { throw Denied(); }
        return new DeveloperTeamPortfolio(results.OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(project => project.TenantId).ToList());
    }

    internal static async Task<IReadOnlyList<DeveloperProjectTeamMember>> ReadActiveSummaryAsync(
        KomunidadDbContext scope, DateTimeOffset now, CancellationToken ct)
    {
        const int previewLimit = 20;
        var active = ActiveTeam(scope, now);
        var previewIds = active.GroupBy(member => member.UserId).OrderBy(group => group.Min(member => member.Sequence))
            .Select(group => group.Key).Take(previewLimit);
        var memberships = await active.Where(member => previewIds.Contains(member.UserId))
            .Select(member => new { member.UserId, member.Role }).ToListAsync(ct);
        var names = await ReadAccountNamesAsync(scope, memberships.Select(member => member.UserId).Distinct().ToArray(), ct);
        return memberships.GroupBy(member => member.UserId)
            .Select(group => new DeveloperProjectTeamMember(names[group.Key], group.Select(member => member.Role.ToString())
                .Order(StringComparer.Ordinal).ToList()))
            .OrderBy(member => member.Username, StringComparer.OrdinalIgnoreCase).ThenBy(member => member.Username, StringComparer.Ordinal)
            .ToList();
    }

    internal static IQueryable<Membership> ActiveTeam(KomunidadDbContext scope, DateTimeOffset now) =>
        scope.Memberships.AsNoTracking().Where(member => ProjectRoles.Contains(member.Role) &&
            !member.IsRevoked && member.StartsAt <= now && member.EndsAt > now);

    private static Task<Dictionary<Guid, string>> ReadAccountNamesAsync(KomunidadDbContext scope, Guid[] memberIds, CancellationToken ct)
        => scope.Database.SqlQuery<TeamAccount>($"""
            SELECT "Id", coalesce("UserName", "Id"::text) AS "Username"
            FROM identity."AspNetUsers" WHERE "Id" = ANY({memberIds})
            """).ToDictionaryAsync(account => account.Id, account => account.Username, ct);

    private static Task<bool> CanManageAsync(KomunidadDbContext scope, Guid user, DateTimeOffset now, CancellationToken ct) =>
        scope.DeveloperProjects.AnyAsync(row => row.Stage != ProjectStage.TurnedOver &&
            scope.Memberships.Any(member => member.UserId == user && member.Role == AssociationRole.DeveloperRepresentative &&
                !member.IsRevoked && member.StartsAt <= now && member.EndsAt > now), ct);

    private static AdministrationException Denied() => new("tenant.access_denied", AdministrationError.Forbidden);
    private sealed record TeamAccount(Guid Id, string Username);
}
