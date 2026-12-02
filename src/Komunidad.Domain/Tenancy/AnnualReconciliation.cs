namespace Komunidad.Domain.Tenancy;

public sealed class AnnualReconciliation
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public int Year { get; private set; }
    public string Funds { get; private set; } = "[]";
    public string Ledger { get; private set; } = "{}";
    public string LedgerSha256 { get; private set; } = "";
    public Guid SubmittedBy { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public string? Outcome { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionReference { get; private set; }

    private AnnualReconciliation() { }

    public AnnualReconciliation(Guid tenantId, Guid id, int year, string funds, string ledger, string ledgerSha256,
        Guid user, DateTimeOffset now) => (TenantId, Id, Year, Funds, Ledger, LedgerSha256, SubmittedBy, SubmittedAt) =
        (tenantId, id, year, funds, ledger, ledgerSha256, user, now);

    public void Decide(string outcome, string reference, Guid user, DateTimeOffset now)
        => (Outcome, DecisionReference, DecidedBy, DecidedAt) = (outcome, reference, user, now);
}
