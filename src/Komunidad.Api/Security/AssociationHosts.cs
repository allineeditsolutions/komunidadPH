namespace Komunidad.Api.Security;

public sealed class AssociationHosts
{
    private readonly Dictionary<string, Guid> _associations = new(StringComparer.OrdinalIgnoreCase);

    public AssociationHosts(IConfiguration configuration)
    {
        var allowedHosts = (configuration["AllowedHosts"] ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in configuration.GetSection("AssociationHosts").GetChildren())
        {
            if (Uri.CheckHostName(entry.Key) != UriHostNameType.Dns || entry.Key.EndsWith('.') || !entry.Key.All(char.IsAscii) ||
                !allowedHosts.Contains(entry.Key) || !Guid.TryParseExact(entry.Value, "D", out var id) || id == Guid.Empty)
            {
                throw new InvalidOperationException("AssociationHosts requires exact DNS names in AllowedHosts and non-empty association UUIDs.");
            }
            _associations.Add(entry.Key, id);
        }
    }

    public Guid? Find(string host) => _associations.TryGetValue(host.TrimEnd('.'), out var id) ? id : null;
}
