namespace Komunidad.Domain.Tenancy;

public sealed class BillingRun
{
    public const long MaxTotalCentavos = 9_000_000_000_000_000;
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public DateOnly Period { get; private set; }
    public DateOnly DueOn { get; private set; }
    public Guid SettingsSnapshotId { get; private set; }
    public string ReviewHash { get; private set; } = string.Empty;
    public Guid? PostedBy { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }
    public int UnitCount { get; private set; }
    public int EntryCount { get; private set; }
    public long TotalCentavos { get; private set; }

    private BillingRun() { }

    public BillingRun(Guid tenantId, DateOnly dueOn, SettingSnapshot snapshot, string reviewHash,
        Guid? postedBy, DateTimeOffset postedAt, int unitCount, int entryCount, long totalCentavos)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        Period = new DateOnly(dueOn.Year, dueOn.Month, 1);
        DueOn = dueOn;
        SettingsSnapshotId = snapshot.Id;
        ReviewHash = reviewHash;
        PostedBy = postedBy;
        PostedAt = postedAt.ToUniversalTime();
        UnitCount = unitCount;
        EntryCount = entryCount;
        TotalCentavos = totalCentavos;
    }
}

public sealed class DuesChargeEntry
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public Guid BillingRunId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid? SpaceId { get; private set; }
    public Guid RateId { get; private set; }
    public decimal Quantity { get; private set; }
    public long AmountCentavos { get; private set; }
    public bool DeveloperLiable { get; private set; }

    private DuesChargeEntry() { }

    public DuesChargeEntry(BillingRun run, Guid unitId, Guid? spaceId, Guid rateId, decimal quantity, long amountCentavos,
        bool developerLiable = false)
    {
        TenantId = run.TenantId;
        Id = Guid.NewGuid();
        BillingRunId = run.Id;
        UnitId = unitId;
        SpaceId = spaceId;
        RateId = rateId;
        Quantity = quantity;
        AmountCentavos = amountCentavos;
        DeveloperLiable = developerLiable;
    }
}
