using System.Text.Json;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

public sealed class SettingsResolver(KomunidadDbContext database)
{
    // Call inside the transaction that reads or creates the business record.
    public async Task<IReadOnlyList<SettingValueItem>> ResolveAsync(AssociationType type, DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        var current = await LatestApprovedAsync(asOf, null, cancellationToken);
        return SettingCatalog.All.Select(definition =>
        {
            var version = current.GetValueOrDefault(definition.Key);
            return new SettingValueItem(definition.Key, definition.Label, definition.Kind, definition.Layer,
                JsonSerializer.Deserialize<JsonElement>(version?.Value ?? definition.Default(type)),
                version?.Id, version?.EffectiveAt, definition.Warning, definition.Minimum, definition.Maximum);
        }).ToList();
    }

    public async Task<IReadOnlyList<AssociationRole>> GrantingRolesAsync(IReadOnlyCollection<AssociationRole> roles,
        string permission, DateTimeOffset asOf, CancellationToken cancellationToken)
    {
        var mappings = SettingCatalog.RoleMappings.Where(x => x.Permission == permission && roles.Contains(x.Role!.Value))
            .ToDictionary(x => x.Role!.Value, x => x.Key);
        if (mappings.Count == 0) { return roles.Where(role => RolePermissions.Grants(role, permission)).ToList(); }

        var current = await LatestApprovedAsync(asOf, mappings.Values.ToArray(), cancellationToken);
        return roles.Where(role => mappings.TryGetValue(role, out var key) && current.TryGetValue(key, out var setting)
            ? setting.Value == "true" : RolePermissions.Grants(role, permission)).ToList();
    }

    private async Task<Dictionary<string, EffectiveSetting>> LatestApprovedAsync(DateTimeOffset asOf, string[]? keys,
        CancellationToken cancellationToken)
    {
        var approved = from version in database.SettingVersions.AsNoTracking()
                       join decision in database.SettingDecisions.AsNoTracking()
                           on new { version.TenantId, version.Id } equals new { decision.TenantId, Id = decision.VersionId }
                       where decision.Approved
                       let effectiveAt = version.RequestedEffectiveAt > decision.DecidedAt
                           ? version.RequestedEffectiveAt.Value : decision.DecidedAt
                       where effectiveAt <= asOf
                       select new { version.Key, version.Id, version.Sequence, version.Value, EffectiveAt = effectiveAt };
        if (keys is not null) { approved = approved.Where(x => keys.Contains(x.Key)); }
        return await approved.GroupBy(x => x.Key)
            .Select(group => group.OrderByDescending(x => x.EffectiveAt).ThenByDescending(x => x.Sequence).First())
            .ToDictionaryAsync(x => x.Key, x => new EffectiveSetting(x.Id, x.Value, x.EffectiveAt), cancellationToken);
    }

    private sealed record EffectiveSetting(Guid Id, string Value, DateTimeOffset EffectiveAt);
}
