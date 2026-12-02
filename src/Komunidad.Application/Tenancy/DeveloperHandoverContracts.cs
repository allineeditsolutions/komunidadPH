namespace Komunidad.Application.Tenancy;

public sealed record DeveloperHandoverCounts(long? LedgerEntries, long? DeveloperAllocations, long Units, long? OwnershipRecords,
    long? AccessAssignments, long? Documents, long? AuditEvents, int OpenItems);
public sealed record DeveloperHandover(Guid TenantId, string ProjectName, string AssociationType, DateTimeOffset AsOf,
    DateOnly TargetTurnover, string Stage, int Readiness, DateOnly ProjectDate, DeveloperHandoverCounts Counts,
    IReadOnlyList<string> OpenItems, bool CanExport, bool CanReviewPackage = false, DateTimeOffset? ApprovedCutoffAt = null);
public sealed record DeveloperHandoverFile(string Name, byte[] Content);
public sealed record DeveloperHandoverSnapshot(DeveloperHandover Preview, IReadOnlyList<DeveloperHandoverFile> Files, bool BoardReview = false);
public sealed record PinDeveloperHandover(Guid Id);
public sealed record CertifyDeveloperHandover(Guid PresidentId, Guid TreasurerId, string? BoardResolution, DateOnly ApprovedOn);
public sealed record SignDeveloperHandover(string? ArchiveSha256);
public sealed record DeveloperHandoverReviewItem(Guid Id, DateTimeOffset PreparedAt, DateTimeOffset SnapshotAt, int Readiness,
    int OpenItems, string ArchiveSha256, DateOnly? ApprovedOn, string? BoardResolution, Guid? PresidentId, Guid? TreasurerId,
    DateTimeOffset? PresidentSignedAt, DateTimeOffset? TreasurerSignedAt, DateTimeOffset? CutoffAt);
public sealed record DeveloperHandoverReviewPage(bool CanPin, bool CanDownload, bool CanCertify, string? SignAs,
    DateTimeOffset AsOf, IReadOnlyList<DeveloperHandoverReviewItem> Items, long? NextCursor);
