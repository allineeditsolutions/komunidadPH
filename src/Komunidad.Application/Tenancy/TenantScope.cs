namespace Komunidad.Application.Tenancy;

/// <summary>
/// Immutable tenant selection for one unit of work. Only trusted application code
/// may construct this after checking membership, or for a tenant-bound background job.
/// This is context, not proof of authorization.
/// </summary>
public sealed class TenantScope
{
    public Guid? TenantId { get; }

    public TenantScope(Guid? tenantId = null)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A tenant identifier cannot be empty.", nameof(tenantId));
        }

        TenantId = tenantId;
    }
}
