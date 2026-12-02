using System.Data;
using Komunidad.Application.Audit;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class DeveloperProjectAdministration(KomunidadDbContext database, DbContextOptions<KomunidadDbContext> options,
    AdministrationActor actor, AuditContext audit, TimeProvider clock, ITenantAccessRecorder accessEvents)
{
    private static readonly ReadinessRequirement[] Requirements = Enum.GetValues<ReadinessRequirement>();

    public async Task<DeveloperProjectPortfolio> ReadPortfolioAsync(PrivacyNotice? notice, CancellationToken ct)
    {
        var user = RequireActor();
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var tenants = await ReadDirectoryAsync(database, ct);
        var sources = new List<DeveloperProjectSource>();
        var projects = new List<DeveloperProjectItem>();
        var canManageTeam = false;
        foreach (var id in tenants)
        {
            await using var scope = new KomunidadDbContext(options, new TenantScope(id), audit);
            await using (var authorization = await scope.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
            {
                var roles = await AdministrationGuard.ActiveRolesAsync(scope, user, now, ct);
                if (!roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperProjectsRead))) { continue; }
                var lead = roles.Contains(AssociationRole.DeveloperRepresentative);
                canManageTeam |= lead;
                var association = await scope.Associations.AsNoTracking().SingleAsync(ct);
                var hasNotice = notice is null ||
                    await new PrivacyAcknowledgments(scope, clock).HasCurrentInTransactionAsync(user, notice, ct);
                if (!await scope.DeveloperProjects.AnyAsync(ct))
                {
                    if (lead) { sources.Add(new DeveloperProjectSource(id, association.Name, !hasNotice)); }
                    continue;
                }
                if (!hasNotice)
                {
                    projects.Add(new DeveloperProjectItem(id, association.Name, association.Type.ToString(), null,
                        roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperHandoverRead))));
                    continue;
                }
            }
            await accessEvents.RecordAsync(id, ct);
            await using var snapshot = await scope.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var currentRoles = await AdministrationGuard.ActiveRolesAsync(scope, user, now, ct);
            if (currentRoles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperProjectsRead)))
            {
                var item = await ReadItemAsync(scope, currentRoles, now, today, ct);
                if (item is not null) { projects.Add(item); }
            }
        }
        if (sources.Count == 0 && projects.Count == 0) { throw Denied(); }
        return new DeveloperProjectPortfolio(today,
            projects.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.TenantId).ToList(),
            sources.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.TenantId).ToList(), canManageTeam);
    }

    public async Task<DeveloperProjectItem> ReadAsync(CancellationToken ct)
    {
        var user = RequireActor();
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperProjectsRead))) { throw Denied(); }
        var item = await ReadItemAsync(database, roles, now, today, ct) ?? throw Missing();
        return roles.Contains(AssociationRole.DeveloperRepresentative) && item.Details?.Stage != nameof(ProjectStage.TurnedOver)
            ? item with { AssignedTeam = await DeveloperTeamAdministration.ReadActiveSummaryAsync(database, now, ct) } : item;
    }

    public async Task<DeveloperReadiness> ReadReadinessAsync(CancellationToken ct)
    {
        var user = RequireActor();
        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperProjectsRead))) { throw Denied(); }
        var project = await database.DeveloperProjects.AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Missing();
        var name = await database.Associations.Select(row => row.Name).SingleAsync(ct);
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var items = await ReadChecklistAsync(now, today, ct);
        var turnedOver = project.Stage == ProjectStage.TurnedOver;
        return new DeveloperReadiness(name, project.TargetTurnover,
            turnedOver ? 0 : Math.Max(0, project.TargetTurnover.DayNumber - today.DayNumber), turnedOver,
            ReadinessPercent(items.Count(row => row.Completed)),
            !turnedOver && roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperReadinessEdit)), items);
    }

    private async Task<List<DeveloperReadinessEntry>> ReadChecklistAsync(DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var duesSettled = await DeveloperDuesLedger.IsSettledAsync(database, now, today, ct);
        var rows = await database.DeveloperReadinessItems.AsNoTracking().ToDictionaryAsync(row => row.Requirement, ct);
        return Requirements.Select(requirement =>
        {
            var row = rows.GetValueOrDefault(requirement);
            return new DeveloperReadinessEntry(requirement.ToString(), requirement == ReadinessRequirement.UnsoldDues ? duesSettled : row?.Completed ?? false,
                row?.Evidence, row?.UpdatedAt, row?.Revision ?? 0, requirement == ReadinessRequirement.UnsoldDues);
        }).ToList();
    }

    public async Task SaveReadinessAsync(string item, SaveDeveloperReadiness request, CancellationToken ct)
    {
        var user = RequireActor();
        var evidence = request.Evidence?.Trim();
        if (evidence == "") { evidence = null; }
        if (!Enum.TryParse<ReadinessRequirement>(item, out var requirement) || requirement.ToString() != item ||
            !Requirements.Contains(requirement) || requirement == ReadinessRequirement.UnsoldDues ||
            request.Completed is not { } completed || request.Revision is not >= 0 ||
            evidence is { Length: > 500 } || evidence?.Any(char.IsControl) == true || (completed && evidence is null))
        {
            throw new AdministrationException("developer_readiness.invalid");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperReadinessEdit))) { throw Denied(); }
        var project = await database.DeveloperProjects.AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Missing();
        if (project.Stage == ProjectStage.TurnedOver) { throw ReadinessConflict(); }
        var row = await database.DeveloperReadinessItems.SingleOrDefaultAsync(entry => entry.Requirement == requirement, ct);
        var revision = row?.Revision ?? 0;
        if ((row?.Completed ?? false) == completed && row?.Evidence == evidence &&
            (revision == request.Revision || revision - 1 == request.Revision)) { return; }
        if (revision != request.Revision) { throw ReadinessConflict(); }
        if (row is null)
        {
            row = new DeveloperReadinessItem(project.TenantId, requirement);
            database.DeveloperReadinessItems.Add(row);
        }
        row.Update(completed, evidence, now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ProvisionAsync(SaveDeveloperProject request, CancellationToken ct)
    {
        RequireActor();
        var fields = Validate(request);
        var source = database.CurrentTenantId ?? throw Denied();
        if (request.Id == source || request.Revision is not null || fields.Stage != ProjectStage.Selling) { throw Invalid(); }
        var associationType = request.Template switch
        {
            "Subdivision" => AssociationType.Hoa.ToString(),
            "Condominium" => AssociationType.Condominium.ToString(),
            _ => throw Invalid()
        };
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        try
        {
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT komunidad.provision_developer_project({source}, {request.Id}, {fields.Name}, {associationType},
                    {fields.Town}, {request.PlannedUnits}, {request.Phases}, {request.TargetTurnover})
                """, ct);
            await transaction.CommitAsync(ct);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InsufficientPrivilege) { throw Denied(); }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.UniqueViolation) { throw Conflict(); }
    }

    public async Task UpdateAsync(SaveDeveloperProject request, CancellationToken ct)
    {
        var user = RequireActor();
        var fields = Validate(request);
        if (request.Revision is not >= 0 || request.Template is not null || request.Id != database.CurrentTenantId)
        {
            throw Invalid();
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        if (!(await AdministrationGuard.ActiveRolesAsync(database, user, clock.GetUtcNow(), ct))
            .Contains(AssociationRole.DeveloperRepresentative)) { throw Denied(); }
        var project = await database.DeveloperProjects.SingleOrDefaultAsync(ct) ?? throw Missing();
        var association = await database.Associations.SingleAsync(ct);
        if (association.Name == fields.Name && project.Town == fields.Town && project.PlannedUnits == request.PlannedUnits &&
            project.Phases == request.Phases && project.TargetTurnover == request.TargetTurnover && project.Stage == fields.Stage &&
            (project.Revision == request.Revision || project.Revision - 1 == request.Revision)) { return; }
        if (project.Stage == ProjectStage.TurnedOver || project.Revision != request.Revision) { throw Conflict(); }
        association.Rename(fields.Name);
        project.Update(fields.Town, request.PlannedUnits, request.Phases, request.TargetTurnover, fields.Stage);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<DeveloperProjectItem?> ReadItemAsync(KomunidadDbContext scope, List<AssociationRole> roles,
        DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var project = await scope.DeveloperProjects.AsNoTracking().SingleOrDefaultAsync(ct);
        if (project is null) { return null; }
        var association = await scope.Associations.AsNoTracking().SingleAsync(ct);
        var registered = await scope.Units.CountAsync(ct);
        var occupancy = await scope.UnitOccupancies.Where(row => (row.Relation == OccupancyRelation.Tenant ||
                row.Relation == OccupancyRelation.Household) && row.StartsOn <= today && (row.EndsOn == null || row.EndsOn > today))
            .Select(row => row.UnitId).Distinct().CountAsync(ct);
        var team = await DeveloperTeamAdministration.ActiveTeam(scope, now).Select(row => row.UserId).Distinct().CountAsync(ct);
        var edit = roles.Contains(AssociationRole.DeveloperRepresentative);
        var readCollections = edit || roles.Any(role => role is AssociationRole.DeveloperProjectManager or AssociationRole.DeveloperAccounting);
        var collections = readCollections ? await new UnitAccessAdministration(scope, actor, clock, new SettingsResolver(scope))
            .ReadProjectCollectionRateInTransactionAsync(now, today, ct) : null;
        var completed = await scope.DeveloperReadinessItems.CountAsync(row => row.Completed, ct);
        var readiness = ReadinessPercent(completed + (await DeveloperDuesLedger.IsSettledAsync(scope, now, today, ct) ? 1 : 0));
        var hasInventory = await scope.DeveloperInventoryUnits.AnyAsync(ct);
        var sold = await scope.DeveloperInventoryUnits.CountAsync(row => row.SoldOn <= today, ct);
        long? outstanding = hasInventory && roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperInventoryRead))
            ? DeveloperDuesLedger.Amount(await DeveloperDuesLedger.Charges(scope, now, today).SumAsync(row => row.OutstandingCentavos, ct))
            : null;
        return new DeveloperProjectItem(association.TenantId, association.Name, association.Type.ToString(),
            new DeveloperProjectDetails(project.Town, project.PlannedUnits, project.Phases, project.TargetTurnover,
                project.Stage.ToString(), project.Revision, registered, occupancy, collections, team, readCollections, edit, readiness,
                hasInventory ? sold : null, outstanding), CanOpenHandover(roles, project.Stage));
    }

    private static int ReadinessPercent(int completed) => (int)Math.Round(100.0 * completed / Requirements.Length);

    private Guid RequireActor() => actor.CompletedMfa && actor.UserId is { } user && audit.ActorId == user ? user : throw Denied();

    internal static async Task<List<Guid>> ReadDirectoryAsync(KomunidadDbContext database, CancellationToken ct)
    {
        await using var directory = await database.Database.BeginTransactionAsync(ct);
        return await database.Database.SqlQueryRaw<Guid>("SELECT komunidad.developer_association_ids() AS \"Value\"").ToListAsync(ct);
    }

    private static (string Name, string Town, ProjectStage Stage) Validate(SaveDeveloperProject request)
    {
        var name = request.Name?.Trim();
        var town = request.Town?.Trim();
        var stage = request.Stage ?? nameof(ProjectStage.Selling);
        if (request.Id == Guid.Empty || name is not { Length: > 0 and <= 200 } || name.Any(char.IsControl) ||
            town is not { Length: > 0 and <= 120 } || town.Any(char.IsControl) ||
            request.PlannedUnits is < 1 or > 1_000_000 || request.Phases is < 1 or > 1000 || request.Phases > request.PlannedUnits ||
            request.TargetTurnover.Year is < 1900 or > 9998 || !Enum.TryParse<ProjectStage>(stage, out var parsed) ||
            parsed.ToString() != stage || !Enum.IsDefined(parsed) || parsed == ProjectStage.TurnedOver) { throw Invalid(); }
        return (name, town, parsed);
    }

    private static AdministrationException Denied() => new("tenant.access_denied", AdministrationError.Forbidden);
    private static AdministrationException Invalid() => new("project.invalid");
    private static AdministrationException Missing() => new("project.not_found", AdministrationError.NotFound);
    private static AdministrationException Conflict() => new("project.conflict", AdministrationError.Conflict);
    private static AdministrationException ReadinessConflict() => new("developer_readiness.conflict", AdministrationError.Conflict);
}
