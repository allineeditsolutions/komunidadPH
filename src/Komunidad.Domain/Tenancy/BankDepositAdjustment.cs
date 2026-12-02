namespace Komunidad.Domain.Tenancy;

public sealed class BankDepositMatch
{
    public Guid TenantId { get; private set; }
    public Guid DepositId { get; private set; }
    public string Bank { get; private set; } = string.Empty;
    public DateOnly StatementOn { get; private set; }
    public string StatementReference { get; private set; } = string.Empty;
    public long AmountCentavos { get; private set; }
    public Guid MatchedBy { get; private set; }
    public DateTimeOffset MatchedAt { get; private set; }

    private BankDepositMatch() { }

    public BankDepositMatch(BankDepositDecision deposit, DateOnly statementOn, string statementReference,
        long amountCentavos, Guid user, DateTimeOffset now)
    {
        TenantId = deposit.TenantId;
        DepositId = deposit.DepositId;
        Bank = deposit.Bank;
        StatementOn = statementOn;
        StatementReference = statementReference;
        AmountCentavos = amountCentavos;
        MatchedBy = user;
        MatchedAt = now.ToUniversalTime();
    }
}

public sealed class BankDepositCorrection
{
    public Guid TenantId { get; private set; }
    public Guid DepositId { get; private set; }
    public Guid Id { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid CorrectedBy { get; private set; }
    public DateTimeOffset CorrectedAt { get; private set; }
    public DateOnly CorrectedOn { get; private set; }

    private BankDepositCorrection() { }

    public BankDepositCorrection(BankDepositDecision deposit, string reason, Guid user, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        TenantId = deposit.TenantId;
        DepositId = deposit.DepositId;
        Reason = reason;
        CorrectedBy = user;
        CorrectedAt = now.ToUniversalTime();
        CorrectedOn = DateOnly.FromDateTime(CorrectedAt.ToOffset(TimeSpan.FromHours(8)).DateTime);
    }
}
