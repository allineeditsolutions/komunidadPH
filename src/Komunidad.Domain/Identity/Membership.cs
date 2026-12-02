namespace Komunidad.Domain.Identity;

public enum AssociationRole
{
    AssociationAdmin, Treasurer, BuildingAdministrator, AdminStaff, BoardMember,
    AuditCommittee, PropertyManager, DeveloperRepresentative, Support,
    Owner, AuthorizedRepresentative, Resident, Guard, Vendor,
    DeveloperProjectManager, DeveloperTurnoverOfficer, DeveloperAccounting, DeveloperCustomerCare
}

public sealed class Membership
{
    public Guid TenantId { get; private set; }
    public long Sequence { get; private set; }
    public Guid UserId { get; private set; }
    public AssociationRole Role { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset? EndsAt { get; private set; }
    public bool IsRevoked { get; private set; }
    public string ChangeReason { get; private set; } = "system";

    private Membership() { }

    public Membership(Guid tenantId, Guid userId, AssociationRole role,
        DateTimeOffset startsAt, DateTimeOffset? endsAt)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty)
        {
            throw new ArgumentException("Tenant and user identifiers are required.");
        }
        if (!Enum.IsDefined(role)) { throw new ArgumentOutOfRangeException(nameof(role)); }
        if (endsAt <= startsAt || (RolePermissions.RequiresMfa(role) && endsAt is null))
        {
            throw new ArgumentException("Officer access requires a finite term, ending after its start.", nameof(endsAt));
        }
        TenantId = tenantId;
        UserId = userId;
        Role = role;
        StartsAt = startsAt.ToUniversalTime();
        EndsAt = endsAt?.ToUniversalTime();
    }

    public void Revoke(string reason = "system")
    {
        if (reason is not ("system" or "access_revoked" or "officer_turnover" or "role_change"))
        {
            throw new ArgumentException("Unsupported membership change reason.", nameof(reason));
        }
        IsRevoked = true;
        ChangeReason = reason;
    }

    public static Membership FromInvitation(Guid tenantId, Guid userId, AssociationRole role,
        DateTimeOffset startsAt, DateTimeOffset? endsAt)
    {
        var membership = new Membership(tenantId, userId, role, startsAt, endsAt);
        membership.ChangeReason = "invitation_accepted";
        return membership;
    }

    public static Membership FromTurnover(Guid tenantId, Guid userId, AssociationRole role,
        DateTimeOffset startsAt, DateTimeOffset endsAt)
    {
        var membership = new Membership(tenantId, userId, role, startsAt, endsAt);
        membership.ChangeReason = "officer_turnover";
        return membership;
    }

    public void Renew(DateTimeOffset startsAt, DateTimeOffset? endsAt, DateTimeOffset now, bool officerTurnover = false)
    {
        if (!IsRevoked && (EndsAt is null || EndsAt > now))
        {
            throw new InvalidOperationException("Active memberships cannot be replaced by invitation.");
        }
        _ = new Membership(TenantId, UserId, Role, startsAt, endsAt);
        StartsAt = startsAt.ToUniversalTime();
        EndsAt = endsAt?.ToUniversalTime();
        IsRevoked = false;
        ChangeReason = officerTurnover ? "officer_turnover" : "invitation_accepted";
    }
}
