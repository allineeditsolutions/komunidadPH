namespace Komunidad.Application.Tenancy;

public sealed record SubmitMaintenanceRequest(Guid Id, Guid UnitId, string? Category, string? Title, string? Details, byte[]? Photo);
public sealed record UpdateMaintenanceRequest(int? Revision, string? Status, Guid? AssigneeId, Guid? VendorId = null);
public sealed record MaintenanceChoice(Guid Id, string Label);
public sealed record MaintenanceItem(Guid Id, string UnitCode, string Category, string Title, string? Details,
    DateTimeOffset RequestedAt, string Status, Guid? AssigneeId, string? AssigneeName, bool HasPhoto, int Revision, Guid? VendorId = null);
public sealed record MaintenancePage(IReadOnlyList<MaintenanceItem> Items, long? NextCursor,
    IReadOnlyList<MaintenanceChoice> Units, IReadOnlyList<MaintenanceChoice> Staff, IReadOnlyList<MaintenanceChoice> Vendors);
public sealed record MaintenancePhoto(byte[] Content, string ContentType);
