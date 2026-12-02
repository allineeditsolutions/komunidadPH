namespace Komunidad.Application.Tenancy;

public sealed record PublishAnnouncement(Guid Id, string? Title, string? Body, bool Emergency, bool EmergencyConfirmed);
public sealed record AnnouncementItem(Guid Id, string Title, string Body, bool Emergency, DateTimeOffset PublishedAt);
public sealed record AnnouncementPage(IReadOnlyList<AnnouncementItem> Items, long? NextCursor);
public sealed record AnnouncementEmailReceipt(int Submitted, int Unconfirmed, int Pending, int AwaitingVerifiedEmail, int Remaining);
public sealed record AnnouncementSmsReceipt(int Submitted, int Unconfirmed, int Skipped, int Pending, int Remaining, bool GatewayAvailable = true);
