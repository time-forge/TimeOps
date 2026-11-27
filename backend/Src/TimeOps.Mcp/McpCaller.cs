using FluentResults;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Mcp.Authentication;

namespace TimeOps.Mcp;

/// <summary>
/// What the access token of the current MCP request allows (scopes, workspaces). Every tool checks through it, so the
/// rules live in one place.
/// </summary>
public sealed class McpCaller(IHttpContextAccessor accessor, IWorkspaceService workspaces)
{
    private System.Security.Claims.ClaimsPrincipal User =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("MCP tool called outside a request.");

    /// <summary>Same text for an unknown slug and one the token may not use (no existence leak).</summary>
    public static string WorkspaceNotFoundMessage(string slug) =>
        $"Workspace '{slug}' was not found or this access token may not use it.";

    public static string MissingScopeMessage(string scope) => $"This access token lacks the scope '{scope}'.";

    public bool HasScope(string scope) => User.HasClaim(McpClaims.Scope, scope);

    /// <summary>Throws the MCP error the client sees as a failed tool call.</summary>
    public void RequireScope(string scope)
    {
        if (!HasScope(scope)) throw new McpException(MissingScopeMessage(scope));
    }

    public bool AllWorkspaces => User.HasClaim(c => c.Type == McpClaims.AllWorkspaces);

    public bool CanAccess(Guid workspaceId) => AllWorkspaces || User.HasClaim(McpClaims.Workspace, workspaceId.ToString());

    /// <summary>Scope check, then the workspace id of <paramref name="slug"/> when the token may use it.</summary>
    public async Task<Guid> RequireWorkspaceAsync(string slug, string scope, CancellationToken ct)
    {
        RequireScope(scope);
        var list = Require(await workspaces.ListAsync(ct));
        var workspace = list.FirstOrDefault(w => string.Equals(w.Slug, slug?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (workspace is null || !CanAccess(workspace.Id)) throw new McpException(WorkspaceNotFoundMessage(slug ?? ""));
        return workspace.Id;
    }

    /// <summary>A service failure becomes a tool error with its messages (never a stack trace).</summary>
    public static T Require<T>(Result<T> result) =>
        result.IsSuccess ? result.Value : throw new McpException(string.Join("; ", result.Errors.Select(e => e.Message)));
}
