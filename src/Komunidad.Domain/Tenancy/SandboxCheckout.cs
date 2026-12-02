namespace Komunidad.Domain.Tenancy;

public sealed class SandboxCheckout
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid PayerId { get; private set; }
    public string Method { get; private set; } = "qrph";
    public long AmountCentavos { get; private set; }
    public long FeeCentavos { get; private set; }
    public string? FeeScheduleVersion { get; private set; }
    public DateTimeOffset AcceptedAt { get; private set; }
    public string Status { get; private set; } = "Opening";
    public string? ProviderSessionId { get; private set; }
    public string? CheckoutUrl { get; private set; }

    private SandboxCheckout() { }

    public SandboxCheckout(Guid tenantId, Guid id, Guid unitId, Guid payerId, long amount, long fee, string? version, DateTimeOffset now)
        => (TenantId, Id, UnitId, PayerId, AmountCentavos, FeeCentavos, FeeScheduleVersion, AcceptedAt) =
            (tenantId, id, unitId, payerId, amount, fee, version, now);

    public void RecordSession(string? providerId, string? checkoutUrl)
    {
        ProviderSessionId = providerId;
        CheckoutUrl = checkoutUrl;
        Status = providerId is null ? "Unconfirmed" : "Ready";
    }
}
