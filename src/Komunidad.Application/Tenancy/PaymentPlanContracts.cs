namespace Komunidad.Application.Tenancy;

public sealed record OfferPaymentPlanRequest(Guid Id, int Months, long ExpectedTotalCentavos, DateOnly ExpectedFirstDueOn, Guid ExpectedOwnerGrantId);
public sealed record PaymentPlanTerms(string UnitCode, long TotalCentavos, DateOnly FirstDueOn, Guid OwnerGrantId);
public sealed record PaymentPlanItem(Guid Id, Guid UnitId, string UnitCode, long TotalCentavos, int Months,
    DateOnly FirstDueOn, string Status, DateTimeOffset? AcceptedAt, PaymentPlanProgress? Progress = null);
public sealed record PaymentPlanProgress(long PaidCentavos, long AdjustedCentavos, long RemainingCentavos,
    long OverdueCentavos, int CoveredInstallments, IReadOnlyList<PaymentPlanInstallment> Installments);
public sealed record PaymentPlanInstallment(DateOnly DueOn, long AmountCentavos, long CoveredCentavos);
