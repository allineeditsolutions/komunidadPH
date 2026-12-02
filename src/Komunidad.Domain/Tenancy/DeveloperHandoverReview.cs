namespace Komunidad.Domain.Tenancy;

public sealed class DeveloperHandoverReview
{
    public const int MaxArchiveBytes = 64 * 1024 * 1024;

    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid PreparedBy { get; private set; }
    public DateTimeOffset PreparedAt { get; private set; }
    public DateTimeOffset SnapshotAt { get; private set; }
    public int Readiness { get; private set; }
    public int OpenItems { get; private set; }
    public string ArchiveSha256 { get; private set; } = "";
    public byte[] Archive { get; private set; } = [];
    public Guid? CertifiedBy { get; private set; }
    public DateTimeOffset? CertifiedAt { get; private set; }
    public Guid? PresidentId { get; private set; }
    public Guid? TreasurerId { get; private set; }
    public string? BoardResolution { get; private set; }
    public DateOnly? ApprovedOn { get; private set; }
    public DateTimeOffset? PresidentSignedAt { get; private set; }
    public DateTimeOffset? TreasurerSignedAt { get; private set; }
    public DateTimeOffset? CutoffAt { get; private set; }

    private DeveloperHandoverReview() { }

    public DeveloperHandoverReview(Guid tenantId, Guid id, Guid preparedBy, DateTimeOffset preparedAt,
        DateTimeOffset snapshotAt, int readiness, int openItems, string archiveSha256, byte[] archive)
    {
        TenantId = tenantId;
        Id = id;
        PreparedBy = preparedBy;
        PreparedAt = preparedAt;
        SnapshotAt = snapshotAt;
        Readiness = readiness;
        OpenItems = openItems;
        ArchiveSha256 = archiveSha256;
        Archive = archive;
    }

    public void Certify(Guid administrator, DateTimeOffset now, Guid president, Guid treasurer, string resolution, DateOnly approvedOn)
    {
        CertifiedBy = administrator;
        CertifiedAt = now;
        PresidentId = president;
        TreasurerId = treasurer;
        BoardResolution = resolution;
        ApprovedOn = approvedOn;
    }

    public void Sign(bool president, DateTimeOffset now, DateTimeOffset? cutoff)
    {
        if (president) { PresidentSignedAt = now; }
        else { TreasurerSignedAt = now; }
        CutoffAt = cutoff;
    }
}
