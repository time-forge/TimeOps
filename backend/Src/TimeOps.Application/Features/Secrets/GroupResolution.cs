using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Secrets;

/// <summary>
/// How a reference picks its value: among the application's attached groups (in order), the <b>last</b> group holding the
/// name wins. The only place that decides it, for secrets (<see cref="SecretResolution"/>) and variables alike.
/// </summary>
public static class GroupResolution
{
    /// <returns>The value of each name, and the names no attached group holds (sorted, distinct).</returns>
    public static (IReadOnlyDictionary<string, T> Found, IReadOnlyList<string> Missing) Resolve<T>(IReadOnlyList<Guid> groupOrder,
        IReadOnlyCollection<string> names, IEnumerable<T> candidates) where T : IGroupedValue
    {
        var rank = new Dictionary<Guid, int>();
        for (var i = 0; i < groupOrder.Count; i++) rank[groupOrder[i]] = i;
        var found = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (!rank.TryGetValue(candidate.GroupId, out var position) || !names.Contains(candidate.Name)) continue;
            if (!found.TryGetValue(candidate.Name, out var current) || rank[current.GroupId] < position) found[candidate.Name] = candidate;
        }
        return (found, [.. names.Where(n => !found.ContainsKey(n)).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal)]);
    }
}
