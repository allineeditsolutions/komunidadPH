namespace Komunidad.Domain.Tenancy;

public sealed class TransparencyDocument
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public string Title { get; private set; } = "";
    public string Category { get; private set; } = "";
    public byte[] Pdf { get; private set; } = [];
    public string Sha256 { get; private set; } = "";
    public Guid PublishedBy { get; private set; }
    public DateTimeOffset PublishedAt { get; private set; }
    public Guid? WithdrawnBy { get; private set; }
    public DateTimeOffset? WithdrawnAt { get; private set; }

    private TransparencyDocument() { }

    public TransparencyDocument(Guid tenantId, Guid id, string title, string category, byte[] pdf, string sha256,
        Guid publishedBy, DateTimeOffset publishedAt)
    {
        TenantId = tenantId;
        Id = id;
        Title = title;
        Category = category;
        Pdf = pdf;
        Sha256 = sha256;
        PublishedBy = publishedBy;
        PublishedAt = publishedAt;
    }

    public void Withdraw(Guid user, DateTimeOffset now)
    {
        WithdrawnBy = user;
        WithdrawnAt = now;
    }
}
