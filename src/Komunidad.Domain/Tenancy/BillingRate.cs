using System.Security.Cryptography;

namespace Komunidad.Domain.Tenancy;

public enum BillingRateTarget { Unit, Parking, Storage, Other }
public enum BillingRateBasis { Flat, PerSqm, PerClass, PerShare }

public sealed class BillingRate
{
    public const long MaxCentavos = 9_000_000_000_000;
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public BillingRateTarget Target { get; private set; }
    public BillingRateBasis Basis { get; private set; }
    public string? RateClass { get; private set; }
    public long AmountCentavos { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public Guid ProposedBy { get; private set; }
    public DateTimeOffset ProposedAt { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public bool? Approved { get; private set; }

    private BillingRate() { }

    public BillingRate(Guid tenantId, BillingRateTarget target, BillingRateBasis basis, string? rateClass,
        long amountCentavos, DateOnly effectiveFrom, Guid proposedBy, DateTimeOffset proposedAt)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        Target = target;
        Basis = basis;
        RateClass = rateClass;
        AmountCentavos = amountCentavos;
        EffectiveFrom = effectiveFrom;
        ProposedBy = proposedBy;
        ProposedAt = proposedAt.ToUniversalTime();
    }

    public void Decide(Guid officerId, DateTimeOffset at, bool approved)
    {
        if (Approved.HasValue || officerId == ProposedBy) { throw new InvalidOperationException("Invalid rate decision."); }
        Approved = approved;
        DecidedBy = officerId;
        DecidedAt = at.ToUniversalTime();
    }
}

public sealed class BillingRateResolution
{
    public Guid TenantId { get; private set; }
    public Guid RateId { get; private set; }
    public byte[] Content { get; private set; } = [];
    public string Sha256 { get; private set; } = string.Empty;

    private BillingRateResolution() { }

    public BillingRateResolution(BillingRate rate, byte[] content)
    {
        TenantId = rate.TenantId;
        RateId = rate.Id;
        Content = content;
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
    }
}
