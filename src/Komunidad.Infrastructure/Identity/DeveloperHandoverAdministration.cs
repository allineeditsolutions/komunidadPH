using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class DeveloperProjectAdministration
{
    private const int HandoverRecordLimit = 100_000;
    private const int HandoverPdfLimit = 32 * 1024 * 1024;
    private static readonly JsonSerializerOptions HandoverJson = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<DeveloperHandover> ReadHandoverAsync(CancellationToken ct) =>
        (await BuildHandoverAsync(includeFiles: false, ct)).Preview;

    public Task<DeveloperHandoverSnapshot> ExportHandoverAsync(CancellationToken ct) =>
        BuildHandoverAsync(includeFiles: true, ct);

    public async Task RecordHandoverExportAsync(DeveloperHandover preview, string archiveHash, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (_, _, access) = await RequireHandoverAsync(now, ct);
        if (preview.TenantId != database.CurrentTenantId ||
            (preview.Counts.LedgerEntries.HasValue && !access.Ledger) ||
            (preview.Counts.OwnershipRecords.HasValue && !access.Ownership) ||
            (preview.Counts.AccessAssignments.HasValue && !access.Assignments) ||
            (preview.Counts.Documents.HasValue && !access.Documents) ||
            (preview.Counts.AuditEvents.HasValue && !access.Audit))
        {
            throw Denied();
        }
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT komunidad.record_developer_handover_export({preview.AsOf}, {now}, {archiveHash})", ct);
        await transaction.CommitAsync(ct);
    }

    public Task<DeveloperHandoverSnapshot> CaptureBoardPackageAsync(CancellationToken ct) =>
        BuildHandoverAsync(includeFiles: true, ct, boardReview: true);

    private async Task<DeveloperHandoverSnapshot> BuildHandoverAsync(bool includeFiles, CancellationToken ct, bool boardReview = false)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var today = InventoryDate(now);
        var (project, association, access) = await RequireHandoverAsync(now, ct);
        var cutoff = await ReadHandoverCutoffAsync(database, ct);
        if (boardReview)
        {
            if (!access.BoardPackage) { throw Denied(); }
            if (cutoff.HasValue || project.Stage == ProjectStage.TurnedOver) { throw HandoverConflict(); }
            access = access with { Ownership = false, Assignments = false, Audit = false };
        }
        var checklist = await ReadChecklistAsync(now, today, ct);
        var openItems = checklist.Where(item => !item.Completed).Select(item => item.Requirement).ToList();
        var ledger = access.Ledger ? HandoverLedgerQueries(now) : [];
        var allocations = from row in database.DeveloperDuesAllocations.AsNoTracking()
                          join payment in database.OfficePayments.AsNoTracking() on row.PaymentId equals payment.Id
                          where payment.PostedAt <= now
                          orderby row.PaymentId, row.ChargeId
                          select new { row.PaymentId, row.ChargeId, row.UnitId, row.AmountCentavos };
        var units = from unit in database.Units.AsNoTracking()
                    join location in database.PropertyNodes.AsNoTracking() on unit.PropertyNodeId equals (Guid?)location.Id into locations
                    from location in locations.DefaultIfEmpty()
                    orderby unit.Sequence
                    select new { unit.Id, unit.Code, Location = location.Code, LocationType = (PropertyNodeKind?)location.Kind };
        var owners = (from occupancy in database.UnitOccupancies.AsNoTracking()
                      join person in database.PropertyPeople.AsNoTracking() on occupancy.PersonId equals person.Id
                      where (occupancy.Relation == OccupancyRelation.Owner || occupancy.Relation == OccupancyRelation.CoOwner) &&
                          occupancy.StartsOn <= today && (occupancy.EndsOn == null || occupancy.EndsOn > today)
                      select new { occupancy.UnitId, person.Id, Name = person.Name, occupancy.Relation }).Distinct()
            .OrderBy(row => row.UnitId).ThenBy(row => row.Id).ThenBy(row => row.Relation);
        var assignments = from grant in database.UnitGrants.AsNoTracking()
                          join membership in database.Memberships.AsNoTracking()
                              on new { grant.UserId, grant.Role } equals new { membership.UserId, membership.Role }
                          where grant.RevokedAt == null && grant.StartsAt <= now && (grant.EndsAt == null || grant.EndsAt > now) &&
                              !membership.IsRevoked && membership.StartsAt <= now && (membership.EndsAt == null || membership.EndsAt > now)
                          orderby grant.Sequence
                          select new { grant.UnitId, grant.UserId, grant.Role, grant.StartsAt, grant.EndsAt };
        var documents = database.TransparencyDocuments.AsNoTracking()
            .Where(row => row.PublishedAt <= now && row.WithdrawnAt == null).OrderBy(row => row.Sequence);
        var auditEvents = database.AuditEvents.AsNoTracking().OrderBy(row => row.Sequence);
        long? ledgerCount = access.Ledger ? 0 : null;
        foreach (var query in ledger) { ledgerCount += await query.LongCountAsync(ct); }
        var counts = new DeveloperHandoverCounts(ledgerCount,
            access.Ledger ? await allocations.LongCountAsync(ct) : null, await units.LongCountAsync(ct),
            access.Ownership ? await owners.LongCountAsync(ct) : null, access.Assignments ? await assignments.LongCountAsync(ct) : null,
            access.Documents ? await documents.LongCountAsync(ct) : null, access.Audit ? await auditEvents.LongCountAsync(ct) : null,
            openItems.Count);
        var totalRecords = (counts.LedgerEntries ?? 0) + (counts.DeveloperAllocations ?? 0) + counts.Units + (counts.OwnershipRecords ?? 0) +
            (counts.AccessAssignments ?? 0) + (counts.Documents ?? 0) + (counts.AuditEvents ?? 0);
        var canExport = totalRecords <= HandoverRecordLimit &&
            (!access.Documents || await documents.SumAsync(row => (long)row.Pdf.Length, ct) <= HandoverPdfLimit);
        var preview = new DeveloperHandover(project.TenantId, association.Name, association.Type.ToString(), now, project.TargetTurnover,
            (cutoff <= now ? ProjectStage.TurnedOver : project.Stage).ToString(),
            ReadinessPercent(checklist.Count - openItems.Count), today, counts, openItems, canExport, access.CanReview, cutoff);
        if (!includeFiles) { return new DeveloperHandoverSnapshot(preview, []); }
        if (!canExport) { throw new AdministrationException("developer_handover.too_large", AdministrationError.Conflict); }

        var files = new List<DeveloperHandoverFile>();
        void AddJson<T>(string name, T value) => files.Add(new DeveloperHandoverFile(name,
            JsonSerializer.SerializeToUtf8Bytes(value, HandoverJson)));
        AddJson("units.json", await units.ToListAsync(ct));
        AddJson("turnover-checklist.json", checklist);
        if (access.Ownership) { AddJson("ownership-register.json", await owners.ToListAsync(ct)); }
        if (access.Assignments) { AddJson("unit-access.json", await assignments.ToListAsync(ct)); }
        if (access.Ledger)
        {
            var entries = new List<HandoverLedgerEntry>();
            foreach (var query in ledger) { entries.AddRange(await query.ToListAsync(ct)); }
            AddJson("unit-ledger.json", entries.OrderBy(row => row.EffectiveOn).ThenBy(row => row.Kind).ThenBy(row => row.Id));
            AddJson("developer-dues-allocations.json", await allocations.ToListAsync(ct));
        }
        if (access.Documents)
        {
            var records = await documents.Select(row => new { row.Id, row.Title, row.Category, row.PublishedAt, row.Pdf })
                .ToListAsync(ct);
            AddJson("documents.json", records.Select(row => new
            {
                row.Id, row.Title, row.Category, row.PublishedAt, File = DocumentPath(row.Id)
            }));
            files.AddRange(records.Select(row => new DeveloperHandoverFile(DocumentPath(row.Id), row.Pdf)));
        }
        if (access.Audit)
        {
            var index = new List<HandoverAuditItem>();
            await foreach (var row in auditEvents.Select(row => new { row.Sequence, row.Payload }).AsAsyncEnumerable().WithCancellation(ct))
            {
                index.Add(ReadHandoverAuditItem(row.Sequence, row.Payload));
            }
            AddJson("audit-event-index.json", index);
        }
        return new DeveloperHandoverSnapshot(preview, files, boardReview);
    }

    private async Task<(DeveloperProject Project, Association Association, HandoverAccess Access)> RequireHandoverAsync(
        DateTimeOffset now, CancellationToken ct)
    {
        var user = RequireActor();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperHandoverRead))) { throw Denied(); }
        var project = await database.DeveloperProjects.AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Missing();
        if (!CanOpenHandover(roles, project.Stage)) { throw Denied(); }
        var association = await database.Associations.AsNoTracking().SingleAsync(ct);
        var managed = roles.Any(role => RolePermissions.Grants(role, RolePermissions.TenantManage));
        var auditRoles = await new SettingsResolver(database).GrantingRolesAsync(roles, RolePermissions.AuditRead, now, ct);
        var access = new HandoverAccess(
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.FinanceReportsRead)),
            managed || (association.Type == AssociationType.Hoa && roles.Contains(AssociationRole.BoardMember)),
            managed,
            await TransparencyAccess.CanReadAsync(database, roles, user, now, ct),
            auditRoles.Count > 0,
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperHandoverReview)),
            roles.Any(role => role is AssociationRole.BoardMember or AssociationRole.Treasurer));
        return (project, association, access);
    }

    internal static bool CanOpenHandover(IReadOnlyCollection<AssociationRole> roles, ProjectStage stage) =>
        roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperHandoverRead) &&
            (stage != ProjectStage.TurnedOver || role is not (AssociationRole.DeveloperRepresentative or AssociationRole.DeveloperTurnoverOfficer)));

    private static string DocumentPath(Guid id) => $"documents/{id:N}.pdf";

    private static HandoverAuditItem ReadHandoverAuditItem(long sequence, string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var item = document.RootElement;
        return new HandoverAuditItem(sequence,
            item.TryGetProperty("occurredAtMicros", out var time) && time.TryGetInt64(out var micros) ? micros : null,
            item.TryGetProperty("action", out var action) ? action.GetString() : null,
            item.TryGetProperty("entity", out var entity) && entity.ValueKind == JsonValueKind.String ? entity.GetString() : null);
    }

    private sealed record HandoverAccess(bool Ledger, bool Ownership, bool Assignments, bool Documents, bool Audit,
        bool CanReview, bool BoardPackage);
    private sealed record HandoverAuditItem(long Sequence, long? OccurredAtMicros, string? Action, string? Entity);
}
