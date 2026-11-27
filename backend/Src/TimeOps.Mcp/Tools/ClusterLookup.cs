using ModelContextProtocol;
using TimeOps.Application.Features.Clusters;
using TimeOps.Contracts.Clusters;

namespace TimeOps.Mcp.Tools;

/// <summary>Finds a cluster of the workspace by id or name (any case). Another workspace's cluster is "not found".</summary>
public static class ClusterLookup
{
    public static string NotFoundMessage(string cluster) =>
        $"Cluster '{cluster}' was not found in this workspace. Use list_clusters to see the names.";

    public static string AmbiguousMessage(string cluster, IEnumerable<ClusterResponse> matches) =>
        $"Several clusters are named '{cluster}' in different case; call again with one of these ids: " +
        string.Join("; ", matches.Select(c => $"{c.Id} ({c.Name})")) + ".";

    public static async Task<ClusterResponse> FindAsync(IClusterService clusters, Guid workspaceId, string cluster, CancellationToken ct)
    {
        var key = cluster?.Trim() ?? "";
        var all = McpCaller.Require(await clusters.ListAsync(workspaceId, ct));
        if (Guid.TryParse(key, out var id)) return all.FirstOrDefault(c => c.Id == id) ?? throw new McpException(NotFoundMessage(key));
        // Names are unique as written; two may differ only by case: the exact one wins, otherwise ask.
        if (all.FirstOrDefault(c => string.Equals(c.Name, key, StringComparison.Ordinal)) is { } exact) return exact;
        var matches = all.Where(c => string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            0 => throw new McpException(NotFoundMessage(key)),
            1 => matches[0],
            _ => throw new McpException(AmbiguousMessage(key, matches)),
        };
    }
}
