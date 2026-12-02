namespace Komunidad.Domain.Tenancy;

public sealed class AnnouncementEmailAttempt
{
    public Guid TenantId { get; private set; }
    public Guid AnnouncementId { get; private set; }
    public Guid RecipientId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public bool? Submitted { get; private set; }

    private AnnouncementEmailAttempt() { }

    public AnnouncementEmailAttempt(Guid tenantId, Guid announcementId, Guid recipientId, Guid requestedBy, DateTimeOffset requestedAt)
        => (TenantId, AnnouncementId, RecipientId, RequestedBy, RequestedAt) =
            (tenantId, announcementId, recipientId, requestedBy, requestedAt);

    public void Complete(bool submitted) => Submitted = submitted;
}
