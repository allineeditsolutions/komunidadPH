namespace Komunidad.Application.Tenancy;

public sealed record CheckoutReviewBalance(string Association, string UnitCode, DateOnly AsOf, long BalanceCentavos, bool PayerFeesEnabled);
public sealed record CheckoutMethodQuote(string Method, long FeeCentavos, long TotalCentavos);
public sealed record CheckoutReview(string Association, string UnitCode, DateOnly AsOf, long BalanceCentavos, long AmountCentavos,
    string? FeeScheduleVersion, IReadOnlyList<CheckoutMethodQuote> Methods, bool SandboxAvailable = false);
public sealed record StartSandboxCheckout(Guid Id, string? Method, long AmountCentavos, long FeeCentavos, string? FeeScheduleVersion);
public sealed record SandboxPaymentAcknowledgment(Guid Reference, long AmountCentavos, long FeeCentavos, DateTimeOffset RecordedAt);
public sealed record SandboxCheckoutStatus(Guid Id, string Status, string? CheckoutUrl, SandboxPaymentAcknowledgment? Acknowledgment = null);
