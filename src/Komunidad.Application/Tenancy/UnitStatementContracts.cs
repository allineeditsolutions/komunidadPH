using Komunidad.Application.Identity;

namespace Komunidad.Application.Tenancy;

public sealed record StatementOpening(DateOnly AsOf, long AmountCentavos);
public sealed record StatementCharge(Guid Id, DateOnly? Period, DateOnly? DueOn, DateOnly EntryOn, string? SpaceCode,
    long AmountCentavos, long BalanceCentavos, Guid? OriginalChargeId, bool CanReverse, string? PaymentMethod, string? InvoiceNumber,
    Guid? OriginalPaymentId, bool PaymentReversed, bool CanDispute, string? DisputeStatus, string? DisputeDecisionReason, bool IsDisputeWaiver,
    bool IsPenalty);
public sealed record UnitStatement(Guid UnitId, string UnitCode, DateOnly AsOf, DateTimeOffset Through,
    StatementOpening? Opening, long DuesCentavos, long ReversalCentavos, long PaymentCentavos,
    long PaymentReversalCentavos, long BalanceCentavos, bool CanPostOfficePayments, bool CanSubmitBankDeposit,
    AdministrationPage<StatementCharge> Charges, bool CanReadPaymentPlan, DateOnly? LeaseStartsOn = null, DateOnly? LeaseEndsOn = null,
    long PenaltyCentavos = 0, long PenaltyCreditCentavos = 0);
public sealed record ResidentHomeBalance(DateOnly AsOf, long BalanceCentavos, long NetDuesCentavos, long NetPenaltyCentavos,
    bool CanSubmitBankDeposit, int OpenDisputes, DateOnly? LeaseStartsOn);
public sealed record ReverseDuesChargeRequest(string Reason);
public sealed record DuesReversalItem(Guid Id, Guid ChargeId, long AmountCentavos, DateOnly EffectiveOn, string Reason);
public sealed record PostOfficePaymentRequest(Guid RequestId, long AmountCentavos, string Method, string? InvoiceNumber);
public sealed record OfficePaymentItem(Guid Id, Guid UnitId, long AmountCentavos, string Method, string? InvoiceNumber,
    DateOnly ReceivedOn);
public sealed record ReverseOfficePaymentRequest(string Reason);
public sealed record OfficePaymentReversalItem(Guid Id, Guid PaymentId, long AmountCentavos, DateOnly EffectiveOn);
