namespace Komunidad.Domain.Tenancy;

public sealed class SettingVersion
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public int Layer { get; private set; }
    public string Value { get; private set; } = string.Empty;
    public Guid ProposedBy { get; private set; }
    public DateTimeOffset ProposedAt { get; private set; }
    public DateTimeOffset? RequestedEffectiveAt { get; private set; }
    public string Reason { get; private set; } = string.Empty;

    private SettingVersion() { }

    public SettingVersion(Guid tenantId, SettingDefinition definition, string value, Guid proposedBy,
        DateTimeOffset proposedAt, DateTimeOffset? requestedEffectiveAt, string reason)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        Key = definition.Key;
        Layer = definition.Layer;
        Value = value;
        ProposedBy = proposedBy;
        ProposedAt = proposedAt.ToUniversalTime();
        RequestedEffectiveAt = requestedEffectiveAt?.ToUniversalTime();
        Reason = reason;
    }
}

public sealed class SettingDecision
{
    public Guid TenantId { get; private set; }
    public Guid VersionId { get; private set; }
    public Guid DecidedBy { get; private set; }
    public DateTimeOffset DecidedAt { get; private set; }
    public bool Approved { get; private set; }

    private SettingDecision() { }

    public SettingDecision(SettingVersion version, Guid decidedBy, DateTimeOffset decidedAt, bool approved)
    {
        TenantId = version.TenantId;
        VersionId = version.Id;
        DecidedBy = decidedBy;
        DecidedAt = decidedAt.ToUniversalTime();
        Approved = approved;
    }
}

public sealed class SettingResolution
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public Guid TenantId { get; private set; }
    public Guid VersionId { get; private set; }
    public byte[] Content { get; private set; } = [];
    public string Sha256 { get; private set; } = string.Empty;

    private SettingResolution() { }

    public SettingResolution(SettingDecision decision, byte[] content)
    {
        TenantId = decision.TenantId;
        VersionId = decision.VersionId;
        Content = content;
        Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content));
    }
}

public sealed class SettingSnapshot
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public DateTimeOffset CapturedAt { get; private set; }
    public string Payload { get; private set; } = string.Empty;

    private SettingSnapshot() { }

    public SettingSnapshot(Guid tenantId, DateTimeOffset capturedAt, string payload)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        CapturedAt = capturedAt.ToUniversalTime();
        Payload = payload;
    }
}
