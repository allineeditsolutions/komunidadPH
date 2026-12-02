namespace Komunidad.Domain.Tenancy;

public sealed class OpeningBalance
{
    public const long MaxCentavos = 9_000_000_000_000;

    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid ImportId { get; private set; }
    public int SourceRow { get; private set; }
    public string SourceHash { get; private set; } = string.Empty;
    public long AmountCentavos { get; private set; }
    public DateOnly AsOf { get; private set; }
    public Guid SubmittedBy { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? FlagReason { get; private set; }

    private OpeningBalance() { }

    public OpeningBalance(Guid tenantId, Guid unitId, Guid importId, int sourceRow, string sourceHash,
        long amountCentavos, DateOnly asOf, Guid submittedBy, DateTimeOffset submittedAt)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        UnitId = unitId;
        ImportId = importId;
        SourceRow = sourceRow;
        SourceHash = sourceHash;
        AmountCentavos = amountCentavos;
        AsOf = asOf;
        SubmittedBy = submittedBy;
        SubmittedAt = submittedAt.ToUniversalTime();
    }

    public void Decide(Guid officerId, DateTimeOffset at, string? flagReason)
    {
        if (DecidedAt.HasValue) { throw new InvalidOperationException("This opening balance was already reviewed."); }
        DecidedBy = officerId;
        DecidedAt = at.ToUniversalTime();
        FlagReason = flagReason;
    }
}

public sealed class UnitOpeningEntry
{
    public Guid TenantId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid OpeningBalanceId { get; private set; }
    public long AmountCentavos { get; private set; }
    public DateOnly AsOf { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }
}
