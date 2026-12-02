namespace Komunidad.Domain.Tenancy;

public enum MaintenanceStatus { New, InProgress, Resolved }

public sealed class MaintenanceRequest
{
    public const int MaxPhotoBytes = 2 * 1024 * 1024;
    public static IReadOnlyList<string> Categories { get; } =
        Array.AsReadOnly(new[] { "Streetlights", "Drainage", "Roads", "Grounds", "Security" });

    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public string Category { get; private set; } = "";
    public string ProtectedTitle { get; private set; } = "";
    public string? ProtectedDetails { get; private set; }
    public byte[]? ProtectedPhoto { get; private set; }
    public string? PhotoType { get; private set; }
    public string? PhotoSha256 { get; private set; }
    public MaintenanceStatus Status { get; private set; }
    public Guid? AssigneeId { get; private set; }
    public Guid? VendorId { get; private set; }
    public string? AssignedVendorName { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public int Revision { get; private set; }

    private MaintenanceRequest() { }

    public MaintenanceRequest(Guid tenantId, Guid id, Guid unitId, Guid requestedBy, DateTimeOffset requestedAt,
        string category, string protectedTitle, string? protectedDetails, byte[]? protectedPhoto, string? photoType,
        string? photoSha256)
    {
        TenantId = tenantId;
        Id = id;
        UnitId = unitId;
        RequestedBy = requestedBy;
        RequestedAt = requestedAt;
        Category = category;
        ProtectedTitle = protectedTitle;
        ProtectedDetails = protectedDetails;
        ProtectedPhoto = protectedPhoto;
        PhotoType = photoType;
        PhotoSha256 = photoSha256;
        Status = MaintenanceStatus.New;
    }
}
