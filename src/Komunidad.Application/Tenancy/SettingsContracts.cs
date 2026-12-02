using System.Text.Json;
using System.Text.Json.Serialization;

namespace Komunidad.Application.Tenancy;

public sealed record ChangeSettingRequest(JsonElement Value, string Reason, DateTimeOffset? EffectiveAt);
public sealed record DecideSettingRequest([property: JsonRequired] bool Approved);
public sealed record ChangeRolePermissionRequest(string Role, string Permission, [property: JsonRequired] bool Granted,
    string Reason, DateTimeOffset? EffectiveAt);
public sealed record RolePermissionItem(string Role, string Permission, bool Granted, bool DefaultGranted,
    Guid? VersionId, DateTimeOffset? EffectiveAt);
public sealed record AssociationRolePermissionsItem(IReadOnlyList<RolePermissionItem> Mappings, bool CanManage, bool CanApprove);
public sealed record SettingValueItem(string Key, string Label, string Kind, int Layer, JsonElement Value,
    Guid? VersionId, DateTimeOffset? EffectiveAt, string? Warning, int? Minimum, int? Maximum);
public sealed record AssociationSettingsItem(Guid TenantId, string Name, string AssociationType,
    IReadOnlyList<SettingValueItem> Settings, bool CanManage, bool CanApprove, Guid UserId);
public sealed record SettingHistoryItem(Guid Id, long Sequence, string Key, int Layer, JsonElement Value,
    Guid ProposedBy, DateTimeOffset ProposedAt, string Reason, DateTimeOffset? EffectiveAt, string Status,
    Guid? DecidedBy, DateTimeOffset? DecidedAt, string? ResolutionSha256 = null);
public sealed record SettingSnapshotItem(Guid Id, DateTimeOffset CapturedAt, IReadOnlyList<SettingValueItem> Settings);
public sealed record SettingsTemplateSource(string? Template, Guid? SourceAssociationId);
public sealed record SettingsTemplateChange(string Key, string Label, int Layer, JsonElement Current, JsonElement Value);
public sealed record SettingsTemplatePreview(string SourceName, string ReviewToken, IReadOnlyList<SettingsTemplateChange> Changes);
public sealed record CopySettingsTemplateRequest(string? Template, Guid? SourceAssociationId, string ReviewToken,
    IReadOnlyList<string>? Keys, string Reason, DateTimeOffset? EffectiveAt);
