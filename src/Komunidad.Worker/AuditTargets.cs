using Komunidad.Infrastructure.Audit;

namespace Komunidad.Worker;

public sealed class AuditTargets(IConfiguration configuration)
{
    private readonly Guid[] _configured = Read(configuration);

    public bool HasExplicitTargets => _configured.Length > 0;

    public async Task<Guid[]> ResolveAsync(AuditVerificationHistory history, AuditCheckpointStore? checkpoints,
        CancellationToken cancellationToken)
    {
        if (HasExplicitTargets) { return [.. _configured, Guid.Empty]; }
        var associations = await history.ListAssociationIdsAsync(cancellationToken);
        var anchored = checkpoints is null ? [] : await checkpoints.ListAssociationIdsAsync(cancellationToken);
        return [.. associations.Union(anchored), Guid.Empty];
    }

    public static string Label(Guid target) => target == Guid.Empty ? "security" : target.ToString("D");

    private static Guid[] Read(IConfiguration configuration)
    {
        return configuration.GetSection("Audit:TenantIds").GetChildren().Select(entry =>
            Guid.TryParse(entry.Value, out var tenant) && tenant != Guid.Empty ? tenant :
                throw new InvalidOperationException("Audit:TenantIds must contain nonempty association UUIDs.")
        ).Distinct().ToArray();
    }
}
