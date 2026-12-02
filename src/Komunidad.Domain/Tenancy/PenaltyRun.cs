namespace Komunidad.Domain.Tenancy;

public sealed class PenaltyRun
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public DateOnly Period { get; private set; }
    public DateOnly AssessedOn { get; private set; }
    public Guid SettingsSnapshotId { get; private set; }
    public string ReviewHash { get; private set; } = string.Empty;
    public int MonthlyPercent { get; private set; }
    public int EntryCount { get; private set; }
    public long TotalCentavos { get; private set; }
    public Guid PostedBy { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }

    private PenaltyRun() { }

    public PenaltyRun(SettingSnapshot snapshot, DateOnly assessedOn, string hash, int monthlyPercent,
        int entryCount, long totalCentavos, Guid postedBy, DateTimeOffset postedAt)
    {
        TenantId = snapshot.TenantId;
        Id = Guid.NewGuid();
        Period = new DateOnly(assessedOn.Year, assessedOn.Month, 1);
        AssessedOn = assessedOn;
        SettingsSnapshotId = snapshot.Id;
        ReviewHash = hash;
        MonthlyPercent = monthlyPercent;
        EntryCount = entryCount;
        TotalCentavos = totalCentavos;
        PostedBy = postedBy;
        PostedAt = postedAt;
    }
}

public sealed class PenaltyEntry
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid RunId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid ChargeId { get; private set; }
    public long PrincipalCentavos { get; private set; }
    public long AmountCentavos { get; private set; }

    private PenaltyEntry() { }

    public PenaltyEntry(PenaltyRun run, Guid unitId, Guid chargeId, long principalCentavos, long amountCentavos)
    {
        TenantId = run.TenantId;
        Id = Guid.NewGuid();
        RunId = run.Id;
        UnitId = unitId;
        ChargeId = chargeId;
        PrincipalCentavos = principalCentavos;
        AmountCentavos = amountCentavos;
    }
}
