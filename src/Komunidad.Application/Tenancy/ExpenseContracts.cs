using Komunidad.Application.Identity;

namespace Komunidad.Application.Tenancy;

public sealed record SubmitExpenseRequest(Guid Id, DateOnly ExpenseOn, string Category, string Fund, string Payee,
    long AmountCentavos, byte[] Evidence);
public sealed record DecideExpenseRequest(bool? Approved, string? Reason);
public sealed record ExpenseItem(Guid Id, DateOnly ExpenseOn, string Category, string Fund, string Payee,
    long AmountCentavos, long ApprovalLimitCentavos, string Status, bool CanDecide, string? DecisionReason);
public sealed record ExpensesPage(DateOnly Today, long ApprovalLimitCentavos, AdministrationPage<ExpenseItem> Expenses);
public sealed record ExpenseEvidence(byte[] Content, string ContentType);
