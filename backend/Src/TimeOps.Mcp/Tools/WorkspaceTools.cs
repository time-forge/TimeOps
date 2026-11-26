using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Domains.Entities;

namespace TimeOps.Mcp.Tools;

/// <summary>A workspace (project) the token may use.</summary>
public sealed record McpWorkspace(Guid Id, string Slug, string Name);

[McpServerToolType]
public static class WorkspaceTools
{
    public const string ListWorkspacesName = "list_workspaces";

    [McpServerTool(Name = ListWorkspacesName, ReadOnly = true, Idempotent = true)]
    [Description("Lists the TimeOps workspaces (projects) this access token may use: id, slug and name. A workspace holds the project's servers, clusters, applications and environments.")]
    public static async Task<IReadOnlyList<McpWorkspace>> ListWorkspaces(McpCaller caller, IWorkspaceService workspaces, CancellationToken ct)
    {
        caller.RequireScope(ApiTokenScopes.McpRead);
        var result = await workspaces.ListAsync(ct);
        if (result.IsFailed) throw new McpException(string.Join("; ", result.Errors.Select(e => e.Message)));
        return result.Value.Where(w => caller.CanAccess(w.Id)).Select(w => new McpWorkspace(w.Id, w.Slug, w.Name)).ToList();
    }
}
