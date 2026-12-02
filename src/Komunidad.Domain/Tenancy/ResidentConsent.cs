namespace Komunidad.Domain.Tenancy;

public sealed class ResidentConsent
{
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public bool CommunityUpdates { get; private set; }

    private ResidentConsent() { }

    public ResidentConsent(Guid tenantId, Guid userId)
    {
        TenantId = tenantId;
        UserId = userId;
        CommunityUpdates = true;
    }

    public void SetCommunityUpdates(bool enabled) => CommunityUpdates = enabled;
}
