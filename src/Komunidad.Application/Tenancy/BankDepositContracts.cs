using System.Text.Json.Serialization;

namespace Komunidad.Application.Tenancy;

public sealed record SubmitBankDepositRequest(Guid RequestId, long AmountCentavos, string Bank, string Reference, byte[] Proof);
public sealed record ReviewBankDepositRequest([property: JsonRequired] bool Approved, string? Reason);
public sealed record BankDepositItem(Guid Id, string UnitCode, long AmountCentavos, string Bank, string Reference, DateTimeOffset SubmittedAt,
    string Status, string? RejectionReason, DateTimeOffset? DecidedAt, bool CanReconcile = false, bool CanCorrect = false,
    BankStatementMatch? StatementMatch = null);
public sealed record BankDepositProof(byte[] Content, string ContentType);
public sealed record ReconcileBankDepositRequest(DateOnly StatementOn, string StatementReference, long AmountCentavos);
public sealed record CorrectBankDepositRequest(string Reason);
public sealed record BankStatementMatch(DateOnly StatementOn, string StatementReference);
