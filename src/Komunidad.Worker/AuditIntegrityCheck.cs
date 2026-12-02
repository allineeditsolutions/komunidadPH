using Komunidad.Application.Audit;
using Komunidad.Domain.Audit;
using Komunidad.Infrastructure.Audit;

namespace Komunidad.Worker;

public sealed class AuditIntegrityCheck(IAuditVerifier verifier, AuditCheckpointStore? checkpoints = null)
{
    public async Task<AuditVerification> VerifyAsync(Guid target, bool publish, CancellationToken cancellationToken)
    {
        if (checkpoints is not null)
        {
            return await checkpoints.VerifyAsync(target, publish, (anchor, token) => target == Guid.Empty
                ? verifier.VerifySecurityCheckpointAsync(anchor, token) : verifier.VerifyTenantAsync(target, token, anchor),
                cancellationToken);
        }
        if (target != Guid.Empty) { return await verifier.VerifyTenantAsync(target, cancellationToken); }
        return new AuditVerification(await verifier.VerifySecurityAsync(cancellationToken), 0, AuditHash.Genesis);
    }
}
