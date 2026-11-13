using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Secrets;

/// <summary>The secrets an application gets for its referenced names, and the names no attached group holds.</summary>
public sealed record ResolvedSecrets(IReadOnlyDictionary<string, WorkspaceSecret> Found, IReadOnlyList<string> Missing)
{
    public AppliedSecret Applied(string name) => new(Found[name].GroupId, Found[name].Version);

    /// <summary>name → group and version, for recording on a run or comparing with one.</summary>
    public IReadOnlyDictionary<string, AppliedSecret> AppliedAll() =>
        Found.ToDictionary(p => p.Key, p => new AppliedSecret(p.Value.GroupId, p.Value.Version), StringComparer.Ordinal);
}

/// <summary>
/// How <c>${{ secrets.NAME }}</c> picks a value: among the application's attached groups (in order), the <b>last</b> group
/// holding the name wins. The only place that decides it: runs, saves, "needs apply", usage and "Save and apply" all
/// call it.
/// </summary>
public static class SecretResolution
{
    public static ResolvedSecrets Resolve(IReadOnlyList<Guid> groupOrder, IReadOnlyCollection<string> names, IEnumerable<WorkspaceSecret> candidates)
    {
        var rank = new Dictionary<Guid, int>();
        for (var i = 0; i < groupOrder.Count; i++) rank[groupOrder[i]] = i;
        var found = new Dictionary<string, WorkspaceSecret>(StringComparer.Ordinal);
        foreach (var secret in candidates)
        {
            if (!rank.TryGetValue(secret.GroupId, out var position) || !names.Contains(secret.Name)) continue;
            if (!found.TryGetValue(secret.Name, out var current) || rank[current.GroupId] < position) found[secret.Name] = secret;
        }
        var missing = names.Where(n => !found.ContainsKey(n)).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        return new ResolvedSecrets(found, missing);
    }

    /// <summary>The groups among <paramref name="groups"/> whose scopes do not allow the target (cluster + namespace).</summary>
    public static IReadOnlyList<SecretGroup> Denied(IEnumerable<SecretGroup> groups, Guid clusterId, string @namespace, Guid? environmentId) =>
        [.. groups.Where(g => !g.Allows(clusterId, @namespace, environmentId)).OrderBy(g => g.Name, StringComparer.Ordinal)];
}
