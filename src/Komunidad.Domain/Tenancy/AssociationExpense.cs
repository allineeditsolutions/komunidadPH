namespace Komunidad.Domain.Tenancy;

public sealed class AssociationExpense
{
    public const int MaxEvidenceBytes = 2 * 1024 * 1024;
    public const long MaxCentavos = 10_000_000_000;
    public static IReadOnlyList<string> Categories { get; } = Array.AsReadOnly(new[]
    {
        "Security", "Garbage collection", "Streetlights and power", "Admin and office",
        "Repairs and maintenance", "Reserve contribution", "Capital project"
    });
    public static IReadOnlyList<string> Funds { get; } = Array.AsReadOnly(new[] { "Operating", "Reserve" });
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public DateOnly ExpenseOn { get; private set; }
    public string Category { get; private set; } = "";
    public string Fund { get; private set; } = "";
    public string Payee { get; private set; } = "";
    public long AmountCentavos { get; private set; }
    public long ApprovalLimitCentavos { get; private set; }
    public Guid SubmittedBy { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public byte[] Evidence { get; private set; } = [];
    public string EvidenceType { get; private set; } = "";
    public string EvidenceSha256 { get; private set; } = "";
    public bool? Approved { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionReason { get; private set; }

    private AssociationExpense() { }

    public AssociationExpense(Guid tenantId, Guid id, DateOnly expenseOn, string category, string fund, string payee,
        long amountCentavos, long approvalLimitCentavos, Guid submittedBy, DateTimeOffset submittedAt,
        byte[] evidence, string evidenceType, string evidenceSha256)
    {
        TenantId = tenantId;
        Id = id;
        ExpenseOn = expenseOn;
        Category = category;
        Fund = fund;
        Payee = payee;
        AmountCentavos = amountCentavos;
        ApprovalLimitCentavos = approvalLimitCentavos;
        SubmittedBy = submittedBy;
        SubmittedAt = submittedAt;
        Evidence = evidence;
        EvidenceType = evidenceType;
        EvidenceSha256 = evidenceSha256;
    }

    public void Decide(bool approved, string? reason, Guid user, DateTimeOffset now)
    {
        Approved = approved;
        DecisionReason = reason;
        DecidedBy = user;
        DecidedAt = now;
    }
}
