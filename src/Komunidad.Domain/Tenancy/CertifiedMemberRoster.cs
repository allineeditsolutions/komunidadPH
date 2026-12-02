namespace Komunidad.Domain.Tenancy;

public sealed class CertifiedMemberRoster
{
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public DateOnly AsOf { get; private set; }
    public int RowCount { get; private set; }
    public byte[] ReferenceCsv { get; private set; } = [];
    public string ReferenceSha256 { get; private set; } = "";
    public Guid CapturedBy { get; private set; }
    public DateTimeOffset CapturedAt { get; private set; }
    public byte[]? SignedPdf { get; private set; }
    public string? CertifiedSha256 { get; private set; }
    public string? Secretary { get; private set; }
    public string? President { get; private set; }
    public Guid? RecordedBy { get; private set; }
    public DateTimeOffset? RecordedAt { get; private set; }

    private CertifiedMemberRoster() { }

    public CertifiedMemberRoster(Guid tenantId, Guid id, DateOnly asOf, int rowCount, byte[] referenceCsv, string hash,
        Guid user, DateTimeOffset now) => (TenantId, Id, AsOf, RowCount, ReferenceCsv, ReferenceSha256, CapturedBy, CapturedAt) =
        (tenantId, id, asOf, rowCount, referenceCsv, hash, user, now);

    public void Record(byte[] pdf, string hash, string secretary, string president, Guid user, DateTimeOffset now)
        => (SignedPdf, CertifiedSha256, Secretary, President, RecordedBy, RecordedAt) = (pdf, hash, secretary, president, user, now);
}
