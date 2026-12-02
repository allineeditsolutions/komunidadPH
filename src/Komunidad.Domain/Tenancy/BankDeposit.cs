namespace Komunidad.Domain.Tenancy;

public sealed class BankDeposit
{
    public const int MaxProofBytes = 2 * 1024 * 1024;
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid SubmittedBy { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public long AmountCentavos { get; private set; }
    public string Bank { get; private set; } = string.Empty;
    public string Reference { get; private set; } = string.Empty;
    public string ProofType { get; private set; } = string.Empty;
    public byte[] Proof { get; private set; } = [];
    public string ProofSha256 { get; private set; } = string.Empty;

    private BankDeposit() { }

    public BankDeposit(Guid id, Guid tenantId, Guid unitId, Guid user, DateTimeOffset now, long amountCentavos,
        string bank, string reference, string proofType, byte[] proof, string digest)
    {
        Id = id;
        TenantId = tenantId;
        UnitId = unitId;
        SubmittedBy = user;
        SubmittedAt = now.ToUniversalTime();
        AmountCentavos = amountCentavos;
        Bank = bank;
        Reference = reference;
        ProofType = proofType;
        Proof = proof;
        ProofSha256 = digest;
    }
}

public sealed class BankDepositDecision
{
    public Guid TenantId { get; private set; }
    public Guid DepositId { get; private set; }
    public bool Approved { get; private set; }
    public string? RejectionReason { get; private set; }
    public string Bank { get; private set; } = string.Empty;
    public string Reference { get; private set; } = string.Empty;
    public Guid DecidedBy { get; private set; }
    public DateTimeOffset DecidedAt { get; private set; }
    public DateOnly DecidedOn { get; private set; }

    private BankDepositDecision() { }

    public BankDepositDecision(BankDeposit deposit, bool approved, string? reason, Guid reviewer, DateTimeOffset now)
    {
        TenantId = deposit.TenantId;
        DepositId = deposit.Id;
        Approved = approved;
        RejectionReason = reason;
        Bank = deposit.Bank;
        Reference = deposit.Reference;
        DecidedBy = reviewer;
        DecidedAt = now.ToUniversalTime();
        DecidedOn = DateOnly.FromDateTime(DecidedAt.ToOffset(TimeSpan.FromHours(8)).DateTime);
    }
}
