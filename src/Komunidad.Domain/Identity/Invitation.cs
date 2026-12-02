namespace Komunidad.Domain.Identity;

public sealed class Invitation
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public string RecipientCiphertext { get; private set; } = string.Empty;
    public string RecipientHash { get; private set; } = string.Empty;
    public Guid? TargetUserId { get; private set; }
    public Guid? UnitId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public AssociationRole Role { get; private set; }
    public Guid? IssuedBy { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset? EndsAt { get; private set; }
    public string Purpose { get; private set; } = string.Empty;
    public string NoticeVersion { get; private set; } = string.Empty;
    public string NoticeHash { get; private set; } = string.Empty;
    public Guid? AcceptedBy { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    private Invitation() { }

    public Invitation(Guid tenantId, string recipientCiphertext, string recipientHash, Guid? targetUserId,
        string tokenHash, AssociationRole role, Guid? issuedBy, DateTimeOffset now, DateTimeOffset expiresAt,
        DateTimeOffset startsAt, DateTimeOffset? endsAt, string purpose, string noticeVersion, string noticeHash, Guid? unitId = null)
    {
        // Reuse membership invariants, including finite officer terms.
        if (issuedBy == Guid.Empty || (issuedBy is null
                ? purpose != "association_bootstrap" || role != AssociationRole.AssociationAdmin
                : purpose == "association_bootstrap"))
        {
            throw new ArgumentException("Invitation issuer and purpose must agree.", nameof(issuedBy));
        }
        if (unitId == Guid.Empty || (purpose == "developer_buyer"
            ? unitId is null || role != AssociationRole.Owner || endsAt is not null
            : unitId is not null))
        {
            throw new ArgumentException("Buyer invitations require a unit and the Owner role.", nameof(unitId));
        }
        _ = new Membership(tenantId, issuedBy ?? tenantId, role, startsAt, endsAt);
        if (expiresAt <= now || expiresAt > now.AddDays(7) || endsAt <= now)
        {
            throw new ArgumentException("Invitation expiry must be within seven days and before access ends.");
        }
        foreach (var value in new[] { recipientCiphertext, recipientHash, tokenHash, purpose, noticeVersion, noticeHash })
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
        }
        TenantId = tenantId;
        Id = Guid.NewGuid();
        RecipientCiphertext = recipientCiphertext;
        RecipientHash = recipientHash;
        TargetUserId = targetUserId;
        UnitId = unitId;
        TokenHash = tokenHash;
        Role = role;
        IssuedBy = issuedBy;
        IssuedAt = now.ToUniversalTime();
        ExpiresAt = expiresAt.ToUniversalTime();
        StartsAt = startsAt.ToUniversalTime();
        EndsAt = endsAt?.ToUniversalTime();
        Purpose = purpose;
        NoticeVersion = noticeVersion;
        NoticeHash = noticeHash;
    }

    public bool IsPendingAt(DateTimeOffset now) => AcceptedAt is null && RevokedAt is null &&
        ExpiresAt > now && (EndsAt is null || EndsAt > now);

    public void Accept(Guid userId, DateTimeOffset now)
    {
        if (!IsPendingAt(now) || userId == Guid.Empty) { throw new InvalidOperationException("Invitation is no longer valid."); }
        AcceptedBy = userId;
        AcceptedAt = now.ToUniversalTime();
    }

    public void Revoke(DateTimeOffset now)
    {
        if (AcceptedAt is not null) { throw new InvalidOperationException("Accepted invitations cannot be revoked."); }
        RevokedAt ??= now.ToUniversalTime();
    }
}
