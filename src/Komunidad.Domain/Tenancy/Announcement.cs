namespace Komunidad.Domain.Tenancy;

public sealed class Announcement
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public string Title { get; private set; } = "";
    public string Body { get; private set; } = "";
    public bool Emergency { get; private set; }
    public Guid PublishedBy { get; private set; }
    public DateTimeOffset PublishedAt { get; private set; }
    public Guid? WithdrawnBy { get; private set; }
    public DateTimeOffset? WithdrawnAt { get; private set; }

    private Announcement() { }

    public Announcement(Guid tenantId, Guid id, string title, string body, bool emergency, Guid publishedBy, DateTimeOffset now)
    {
        TenantId = tenantId;
        Id = id;
        Title = title;
        Body = body;
        Emergency = emergency;
        PublishedBy = publishedBy;
        PublishedAt = now;
    }

    public void Withdraw(Guid user, DateTimeOffset now)
    {
        WithdrawnBy = user;
        WithdrawnAt = now;
    }
}
