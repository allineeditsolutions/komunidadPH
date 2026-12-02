namespace Komunidad.Application.Tenancy;

public sealed record CaptureMemberRoster(Guid Id);
public sealed record CertifiedMemberRosterItem(Guid Id, DateOnly AsOf, int RowCount, string ReferenceSha256,
    DateTimeOffset CapturedAt, DateTimeOffset? RecordedAt, string? Secretary, string? President, string? CertifiedSha256);
public sealed record CertifiedMemberRosterPage(IReadOnlyList<CertifiedMemberRosterItem> Items, long? NextCursor);
public sealed record CertifiedMemberRosterFile(DateOnly AsOf, byte[] Content);
