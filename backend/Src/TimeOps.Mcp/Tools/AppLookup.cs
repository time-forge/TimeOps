using ModelContextProtocol;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;

namespace TimeOps.Mcp.Tools;

/// <summary>
/// Finds an application by id or name (any case: names are lowercase). Names are unique per cluster + namespace only, so a name matching several returns
/// an error listing them (id, cluster, namespace) and the agent retries with the id.
/// </summary>
public static class AppLookup
{
    public static string NotFoundMessage(string application) =>
        $"Application '{application}' was not found in this workspace. Use list_applications to see the names; for workloads not deployed by TimeOps use list_cluster_resources (kind pods) with search.";

    public static string AmbiguousMessage(string name, IEnumerable<AppSummaryResponse> matches) =>
        $"Several applications are named '{name}'; call again with one of these ids: " +
        string.Join("; ", matches.Select(a => $"{a.Id} (cluster {a.ClusterName ?? a.ClusterId.ToString()}, namespace {a.Namespace})")) + ".";

    public static async Task<AppResponse> FindAsync(IAppService apps, Guid workspaceId, string application, CancellationToken ct)
    {
        var key = application?.Trim() ?? "";
        if (Guid.TryParse(key, out var id))
        {
            var byId = await apps.GetAsync(workspaceId, id, ct);
            return byId.IsSuccess ? byId.Value : throw new McpException(NotFoundMessage(key));
        }

        var matches = McpCaller.Require(await apps.ListByNameAsync(workspaceId, key, ct));
        return matches.Count switch
        {
            0 => throw new McpException(NotFoundMessage(key)),
            1 => McpCaller.Require(await apps.GetAsync(workspaceId, matches[0].Id, ct)),
            _ => throw new McpException(AmbiguousMessage(key, matches)),
        };
    }
}
