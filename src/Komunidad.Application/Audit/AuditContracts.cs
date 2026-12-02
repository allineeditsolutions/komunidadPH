using System.Text.Json;

namespace Komunidad.Application.Audit;

public sealed record AuditItem(long Sequence, JsonElement Event, string PreviousHash, string Hash, string CanonicalPayload);
public sealed record AuditPage(IReadOnlyList<AuditItem> Items, long? NextCursor, long Through);
public sealed record AuditVerification(bool IsValid, long EventsChecked, string LastHash, long? InvalidSequence = null);
public sealed record AuditAnchor(long Sequence, string Hash);

public interface IAuditReader
{
    Task<AuditPage> ReadAsync(long after, int limit, CancellationToken cancellationToken, long? through = null);
}

public interface IAuditVerifier
{
    Task<AuditVerification> VerifyTenantAsync(Guid tenantId, CancellationToken cancellationToken, AuditAnchor? anchor = null);
    Task<bool> VerifySecurityAsync(CancellationToken cancellationToken);
    Task<AuditVerification> VerifySecurityCheckpointAsync(AuditAnchor? anchor, CancellationToken cancellationToken);
}

public interface ITenantAccessRecorder
{
    Task RecordAsync(Guid tenantId, CancellationToken cancellationToken);
}

public interface ISecurityEventWriter
{
    Task RecordAsync(string action, Guid? actorId, Guid? candidateTenantId, CancellationToken cancellationToken);
}
