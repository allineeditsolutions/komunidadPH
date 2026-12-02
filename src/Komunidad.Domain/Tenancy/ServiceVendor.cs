namespace Komunidad.Domain.Tenancy;

public sealed class ServiceVendor
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public string Name { get; private set; } = "";
    public string Service { get; private set; } = "";
    public decimal? Rating { get; private set; }
    public bool Active { get; private set; }
    public string Documents { get; private set; } = "[]";
    public int Revision { get; private set; }

    private ServiceVendor() { }

    public ServiceVendor(Guid tenantId, Guid id, string name, string service, decimal? rating, bool active, string documents)
    {
        TenantId = tenantId;
        Id = id;
        Name = name;
        Service = service;
        Rating = rating;
        Active = active;
        Documents = documents;
    }

    public void Update(string name, string service, decimal? rating, bool active, string documents)
    {
        Name = name;
        Service = service;
        Rating = rating;
        Active = active;
        Documents = documents;
        Revision++;
    }
}
