namespace Komunidad.Domain.Tenancy;

public sealed class VisitorPass
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid HostId { get; private set; }
    public string VisitorNameProtected { get; private set; } = "";
    public string CodeProtected { get; private set; } = "";
    public string CodeHash { get; private set; } = "";
    public string TokenHash { get; private set; } = "";
    public DateOnly VisitOn { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset EndsAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    private VisitorPass() { }

    public VisitorPass(Guid tenantId, Guid id, Guid unit, Guid host, string name, string code, string codeHash,
        string tokenHash, DateOnly date, DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset now)
    {
        (TenantId, Id, UnitId, HostId) = (tenantId, id, unit, host);
        (VisitorNameProtected, CodeProtected, CodeHash, TokenHash) = (name, code, codeHash, tokenHash);
        (VisitOn, StartsAt, EndsAt, CreatedAt) = (date, startsAt, endsAt, now);
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

public sealed class VisitorCodeKey
{
    public Guid TenantId { get; private set; }
    public string ProtectedKey { get; private set; } = "";
    private VisitorCodeKey() { }
    public VisitorCodeKey(Guid tenantId, string protectedKey) => (TenantId, ProtectedKey) = (tenantId, protectedKey);
}
