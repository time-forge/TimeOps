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
/// How <c>${{ secrets.NAME }}</c> picks a value: the last attached group holding the name wins (<see cref="GroupResolution"/>).
/// Runs, saves, "needs apply", usage and "Save and apply" all call it.
/// </summary>
public static class SecretResolution
{
    public static ResolvedSecrets Resolve(IReadOnlyList<Guid> groupOrder, IReadOnlyCollection<string> names, IEnumerable<WorkspaceSecret> candidates)
    {
        var (found, missing) = GroupResolution.Resolve(groupOrder, names, candidates);
        return new ResolvedSecrets(found, missing);
    }

    /// <summary>The groups among <paramref name="groups"/> whose scopes do not allow the target (cluster + namespace).</summary>
    public static IReadOnlyList<VariableGroup> Denied(IEnumerable<VariableGroup> groups, Guid clusterId, string @namespace, Guid? environmentId) =>
        [.. groups.Where(g => !g.Allows(clusterId, @namespace, environmentId)).OrderBy(g => g.Name, StringComparer.Ordinal)];
}
