using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Komunidad.Application.Audit;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class SettingsAdministration(KomunidadDbContext database, SettingsResolver resolver,
    AdministrationActor actor, TimeProvider clock, DbContextOptions<KomunidadDbContext> options, ITenantAccessRecorder accessRecorder)
{
    public async Task<AssociationRolePermissionsItem> ReadRolePermissionsAsync(DateTimeOffset? asOf,
        CancellationToken cancellationToken)
    {
        var current = await ReadAsync(asOf, cancellationToken);
        var settings = current.Settings.ToDictionary(x => x.Key);
        var mappings = SettingCatalog.RoleMappings.Select(definition =>
        {
            var value = settings[definition.Key];
            var role = definition.Role!.Value;
            return new RolePermissionItem(role.ToString(), definition.Permission!, value.Value.GetBoolean(),
                RolePermissions.Grants(role, definition.Permission!), value.VersionId, value.EffectiveAt);
        }).ToList();
        return new AssociationRolePermissionsItem(mappings, current.CanManage, current.CanApprove);
    }

    public Task<SettingHistoryItem> ProposeRolePermissionAsync(ChangeRolePermissionRequest request,
        CancellationToken cancellationToken)
    {
        var definition = SettingCatalog.RoleMappings.SingleOrDefault(x => x.Role.ToString() == request.Role &&
            x.Permission == request.Permission) ?? throw new AdministrationException("settings.role_permission_not_configurable");
        return ProposeAsync(definition.Key, new ChangeSettingRequest(JsonSerializer.SerializeToElement(request.Granted),
            request.Reason, request.EffectiveAt), cancellationToken);
    }

    public async Task<AssociationSettingsItem> ReadAsync(DateTimeOffset? asOf, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var roles = await RequireAsync(RolePermissions.SettingsRead, cancellationToken);
        var association = await database.Associations.AsNoTracking().SingleAsync(cancellationToken);
        var settings = await resolver.ResolveAsync(association.Type, asOf?.ToUniversalTime() ?? clock.GetUtcNow(), cancellationToken);
        return new AssociationSettingsItem(association.TenantId, association.Name, association.Type.ToString(), settings,
            roles.Any(x => RolePermissions.Grants(x, RolePermissions.SettingsManage)),
            roles.Any(x => RolePermissions.Grants(x, RolePermissions.SettingsApprove)), actor.UserId!.Value);
    }

    public async Task<SettingHistoryItem> ProposeAsync(string key, ChangeSettingRequest request, CancellationToken cancellationToken)
    {
        var definition = SettingCatalog.All.SingleOrDefault(x => x.Key == key)
            ?? throw new AdministrationException("settings.key_not_configurable");
        if (!definition.IsValid(request.Value)) { throw new AdministrationException("settings.invalid_value"); }
        ValidateReason(request.Reason);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        await RequireAsync(RolePermissions.SettingsManage, cancellationToken);
        var now = clock.GetUtcNow();
        ValidateEffectiveTime(request.EffectiveAt, now);
        if (definition.Layer == 3 && await database.SettingVersions.AnyAsync(x => x.Key == key &&
            !database.SettingDecisions.Any(d => d.VersionId == x.Id), cancellationToken))
        {
            throw new AdministrationException("settings.pending_exists", AdministrationError.Conflict);
        }
        var (version, decision) = AddVersion(definition, request.Value, request.Reason, request.EffectiveAt, now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Describe(version, decision, now);
    }

    public async Task<SettingsTemplatePreview> PreviewTemplateAsync(SettingsTemplateSource source, PrivacyNotice? sourceNotice,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var template = await LoadTemplateAsync(source, sourceNotice, now, cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await RequireAsync(RolePermissions.SettingsManage, cancellationToken);
        return await BuildPreviewAsync(source, template, now, cancellationToken);
    }

    public async Task<IReadOnlyList<SettingHistoryItem>> CopyTemplateAsync(CopySettingsTemplateRequest request, PrivacyNotice? sourceNotice,
        CancellationToken cancellationToken)
    {
        ValidateReason(request.Reason);
        var keys = request.Keys;
        if (keys is null || keys.Count == 0 || keys.Count > SettingCatalog.All.Count || keys.Distinct().Count() != keys.Count)
        {
            throw new AdministrationException("settings.template_selection_invalid");
        }

        var source = new SettingsTemplateSource(request.Template, request.SourceAssociationId);
        var template = await LoadTemplateAsync(source, sourceNotice, clock.GetUtcNow(), cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        await RequireAsync(RolePermissions.SettingsManage, cancellationToken);
        var now = clock.GetUtcNow();
        ValidateEffectiveTime(request.EffectiveAt, now);
        var preview = await BuildPreviewAsync(source, template, now, cancellationToken);
        if (preview.ReviewToken != request.ReviewToken)
        {
            throw new AdministrationException("settings.template_review_changed", AdministrationError.Conflict);
        }
        var selected = preview.Changes.Where(change => keys.Contains(change.Key)).ToList();
        if (selected.Count != keys.Count) { throw new AdministrationException("settings.template_selection_invalid"); }

        if (await database.SettingVersions.AnyAsync(version => keys.Contains(version.Key) &&
            (!database.SettingDecisions.Any(decision => decision.VersionId == version.Id) ||
             database.SettingDecisions.Any(decision => decision.VersionId == version.Id && decision.Approved &&
                 (version.RequestedEffectiveAt > now || decision.DecidedAt > now))), cancellationToken))
        {
            throw new AdministrationException("settings.template_conflicting_change", AdministrationError.Conflict);
        }

        var versions = selected.Select(change => AddVersion(SettingCatalog.All.Single(x => x.Key == change.Key),
            change.Value, request.Reason, request.EffectiveAt, now)).ToList();
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return versions.Select(x => Describe(x.Version, x.Decision, now)).ToList();
    }

    private async Task<TemplateValues> LoadTemplateAsync(SettingsTemplateSource source, PrivacyNotice? sourceNotice,
        DateTimeOffset now, CancellationToken ct)
    {
        if (source.SourceAssociationId is null && source.Template is "hoa" or "condominium")
        {
            var type = source.Template == "hoa" ? AssociationType.Hoa : AssociationType.Condominium;
            return new TemplateValues(type == AssociationType.Hoa ? "HOA defaults" : "Condominium defaults",
                SettingCatalog.All.ToDictionary(x => x.Key, x => JsonSerializer.Deserialize<JsonElement>(x.Default(type))));
        }
        if (source.Template is not null || source.SourceAssociationId is not { } sourceId || sourceId == Guid.Empty ||
            sourceId == database.CurrentTenantId)
        {
            throw new AdministrationException("settings.template_source_invalid");
        }

        TemplateValues template;
        await using (var lookup = new KomunidadDbContext(options, new TenantScope(sourceId)))
        await using (var transaction = await lookup.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
        {
            await RequireAsync(RolePermissions.SettingsManage, ct, lookup);
            if (sourceNotice is not null && !await new PrivacyAcknowledgments(lookup, clock)
                .HasCurrentInTransactionAsync(actor.UserId!.Value, sourceNotice, ct))
            {
                throw new AdministrationException("settings.template_source_notice_required", AdministrationError.Forbidden);
            }
            var association = await lookup.Associations.AsNoTracking().SingleAsync(ct);
            var settings = await new SettingsResolver(lookup).ResolveAsync(association.Type, now, ct);
            template = new TemplateValues(association.Name, settings.ToDictionary(x => x.Key, x => x.Value));
        }
        await accessRecorder.RecordAsync(sourceId, ct);
        return template;
    }

    private async Task<SettingsTemplatePreview> BuildPreviewAsync(SettingsTemplateSource source, TemplateValues template,
        DateTimeOffset now, CancellationToken ct)
    {
        var type = await database.Associations.Select(x => x.Type).SingleAsync(ct);
        var current = await resolver.ResolveAsync(type, now, ct);
        var changes = current.Where(x => !JsonElement.DeepEquals(x.Value, template.Values[x.Key]))
            .Select(x => new SettingsTemplateChange(x.Key, x.Label, x.Layer, x.Value, template.Values[x.Key])).ToList();
        var review = JsonSerializer.SerializeToUtf8Bytes(new { database.CurrentTenantId, Source = source, Changes = changes });
        return new SettingsTemplatePreview(template.Name, Convert.ToHexStringLower(SHA256.HashData(review)), changes);
    }

    private sealed record TemplateValues(string Name, IReadOnlyDictionary<string, JsonElement> Values);

    private (SettingVersion Version, SettingDecision? Decision) AddVersion(SettingDefinition definition, JsonElement value,
        string reason, DateTimeOffset? effectiveAt, DateTimeOffset now)
    {
        var version = new SettingVersion(database.CurrentTenantId!.Value, definition, value.GetRawText(),
            actor.UserId!.Value, now, effectiveAt, reason);
        database.SettingVersions.Add(version);
        if (definition.Layer != 2) { return (version, null); }
        var decision = new SettingDecision(version, actor.UserId.Value, now, approved: true);
        database.SettingDecisions.Add(decision);
        return (version, decision);
    }

    private static void ValidateReason(string reason)
    {
        if (reason is not ("routine_update" or "board_decision" or "policy_change" or "correction"))
        {
            throw new AdministrationException("settings.invalid_reason");
        }
    }

    private static void ValidateEffectiveTime(DateTimeOffset? effectiveAt, DateTimeOffset now)
    {
        if (effectiveAt < now || effectiveAt == DateTimeOffset.MaxValue)
        {
            throw new AdministrationException("settings.invalid_effective_at");
        }
    }

    public Task<SettingHistoryItem> ApproveWithResolutionAsync(Guid id, byte[] content, CancellationToken cancellationToken)
    {
        if (content.Length > SettingResolution.MaxBytes)
        {
            throw new AdministrationException("settings.resolution_too_large");
        }
        if (content.Length <= 5 || !content.AsSpan().StartsWith("%PDF-"u8))
        {
            throw new AdministrationException("settings.resolution_invalid");
        }
        return ApplyDecisionAsync(id, true, content, cancellationToken);
    }

    public Task<SettingHistoryItem> DecideAsync(Guid id, DecideSettingRequest request, CancellationToken cancellationToken)
        => ApplyDecisionAsync(id, request.Approved, null, cancellationToken);

    private async Task<SettingHistoryItem> ApplyDecisionAsync(Guid id, bool approved, byte[]? resolutionContent,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        await RequireAsync(RolePermissions.SettingsApprove, cancellationToken);
        var version = await database.SettingVersions.SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new AdministrationException("settings.version_not_found", AdministrationError.NotFound);
        if (version.Layer != 3 || await database.SettingDecisions.AnyAsync(x => x.VersionId == id, cancellationToken))
        {
            throw new AdministrationException("settings.already_decided", AdministrationError.Conflict);
        }
        if (version.ProposedBy == actor.UserId)
        {
            throw new AdministrationException("settings.independent_approval_required", AdministrationError.Forbidden);
        }
        var now = clock.GetUtcNow();
        var decision = new SettingDecision(version, actor.UserId!.Value, now, approved);
        database.SettingDecisions.Add(decision);
        var resolution = resolutionContent is null ? null : new SettingResolution(decision, resolutionContent);
        if (resolution is not null) { database.SettingResolutions.Add(resolution); }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Describe(version, decision, now, resolution?.Sha256);
    }

    public async Task<byte[]> ReadResolutionAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await RequireAsync(RolePermissions.SettingsRead, cancellationToken);
        return await database.SettingResolutions.AsNoTracking().Where(x => x.VersionId == id)
            .Select(x => x.Content).SingleOrDefaultAsync(cancellationToken)
            ?? throw new AdministrationException("settings.resolution_not_found", AdministrationError.NotFound);
    }

    public async Task<AdministrationPage<SettingHistoryItem>> HistoryAsync(long before, int limit, bool pendingOnly,
        CancellationToken cancellationToken)
    {
        AdministrationGuard.ValidateCursor(before, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await RequireAsync(RolePermissions.SettingsRead, cancellationToken);
        var versions = database.SettingVersions.AsNoTracking().Where(x => before == 0 || x.Sequence < before);
        if (pendingOnly)
        {
            versions = versions.Where(x => x.Layer == 3 && !database.SettingDecisions.Any(d => d.VersionId == x.Id));
        }
        var rows = await versions.OrderByDescending(x => x.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
        var ids = rows.Select(x => x.Id).ToArray();
        var decisions = await database.SettingDecisions.AsNoTracking().Where(x => ids.Contains(x.VersionId))
            .ToDictionaryAsync(x => x.VersionId, cancellationToken);
        var resolutions = await database.SettingResolutions.AsNoTracking().Where(x => ids.Contains(x.VersionId))
            .Select(x => new { x.VersionId, x.Sha256 }).ToDictionaryAsync(x => x.VersionId, x => x.Sha256, cancellationToken);
        var now = clock.GetUtcNow();
        return new AdministrationPage<SettingHistoryItem>(rows.Take(limit)
            .Select(x => Describe(x, decisions.GetValueOrDefault(x.Id), now, resolutions.GetValueOrDefault(x.Id))).ToList(),
            rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task<SettingSnapshotItem> SnapshotAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        await RequireAsync(RolePermissions.SettingsManage, cancellationToken);
        var now = clock.GetUtcNow();
        var type = await database.Associations.Select(x => x.Type).SingleAsync(cancellationToken);
        var settings = await resolver.ResolveAsync(type, now, cancellationToken);
        var snapshot = new SettingSnapshot(database.CurrentTenantId!.Value, now, JsonSerializer.Serialize(settings, JsonSerializerOptions.Web));
        database.SettingSnapshots.Add(snapshot);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new SettingSnapshotItem(snapshot.Id, snapshot.CapturedAt, settings);
    }

    public async Task<SettingSnapshotItem> ReadSnapshotAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await RequireAsync(RolePermissions.SettingsRead, cancellationToken);
        var snapshot = await database.SettingSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new AdministrationException("settings.snapshot_not_found", AdministrationError.NotFound);
        return new SettingSnapshotItem(snapshot.Id, snapshot.CapturedAt,
            JsonSerializer.Deserialize<List<SettingValueItem>>(snapshot.Payload, JsonSerializerOptions.Web)!);
    }

    private async Task<List<AssociationRole>> RequireAsync(string permission, CancellationToken cancellationToken,
        KomunidadDbContext? source = null)
    {
        if (actor.UserId is not { } userId || !actor.CompletedMfa)
        {
            throw new AdministrationException("settings.access_denied", AdministrationError.Forbidden);
        }
        var roles = await AdministrationGuard.ActiveRolesAsync(source ?? database, userId, clock.GetUtcNow(), cancellationToken);
        if (!roles.Any(x => RolePermissions.Grants(x, permission)))
        {
            throw new AdministrationException("settings.access_denied", AdministrationError.Forbidden);
        }
        return roles;
    }

    private static SettingHistoryItem Describe(SettingVersion version, SettingDecision? decision, DateTimeOffset now,
        string? resolutionSha256 = null)
    {
        var effectiveAt = decision?.Approved == true
            ? (version.RequestedEffectiveAt > decision.DecidedAt ? version.RequestedEffectiveAt : decision.DecidedAt)
            : version.RequestedEffectiveAt;
        var status = decision is null ? "pending" : !decision.Approved ? "rejected" :
            effectiveAt > now ? "scheduled" : "approved";
        return new SettingHistoryItem(version.Id, version.Sequence, version.Key, version.Layer,
            JsonSerializer.Deserialize<JsonElement>(version.Value), version.ProposedBy, version.ProposedAt,
            version.Reason, effectiveAt, status, decision?.DecidedBy, decision?.DecidedAt, resolutionSha256);
    }
}
