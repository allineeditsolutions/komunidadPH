namespace Komunidad.Domain.Tenancy;

public sealed class PrivacyRequest
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid RequestedBy { get; private set; }
    public string Kind { get; private set; } = "";
    public string ProtectedDetails { get; private set; } = "";
    public DateTimeOffset RequestedAt { get; private set; }
    public Guid? ClosedBy { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? Outcome { get; private set; }
    public string? ProtectedResponse { get; private set; }
    public bool ExportApproved { get; private set; }
    public bool NotifyByEmail { get; private set; }

    private PrivacyRequest() { }

    public PrivacyRequest(Guid tenantId, Guid id, Guid requestedBy, string kind, string protectedDetails, DateTimeOffset now, bool notifyByEmail = false)
    {
        TenantId = tenantId;
        Id = id;
        RequestedBy = requestedBy;
        Kind = kind;
        ProtectedDetails = protectedDetails;
        RequestedAt = now;
        NotifyByEmail = notifyByEmail;
    }

    public void Close(Guid officer, DateTimeOffset now, string outcome, string protectedResponse, bool approveExport)
    {
        ClosedBy = officer;
        ClosedAt = now;
        Outcome = outcome;
        ProtectedResponse = protectedResponse;
        ExportApproved = approveExport;
    }
}
