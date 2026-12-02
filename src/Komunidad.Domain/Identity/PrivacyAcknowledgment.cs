namespace Komunidad.Domain.Identity;

public sealed class PrivacyAcknowledgment
{
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string NoticeVersion { get; private set; } = string.Empty;
    public string NoticeHash { get; private set; } = string.Empty;
    public DateTimeOffset AcceptedAt { get; private set; }

    private PrivacyAcknowledgment() { }

    public PrivacyAcknowledgment(Guid tenantId, Guid userId, string noticeVersion, string noticeHash, DateTimeOffset now)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty) { throw new ArgumentException("Tenant and user are required."); }
        ArgumentException.ThrowIfNullOrWhiteSpace(noticeVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(noticeHash);
        TenantId = tenantId;
        UserId = userId;
        NoticeVersion = noticeVersion;
        NoticeHash = noticeHash;
        AcceptedAt = now.ToUniversalTime();
    }
}
