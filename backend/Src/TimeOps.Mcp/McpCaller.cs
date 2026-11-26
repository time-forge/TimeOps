using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using TimeOps.Mcp.Authentication;

namespace TimeOps.Mcp;

/// <summary>What the access token of the current MCP request allows (scopes, workspaces). Tools check through it.</summary>
public sealed class McpCaller(IHttpContextAccessor accessor)
{
    private System.Security.Claims.ClaimsPrincipal User =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("MCP tool called outside a request.");

    public bool HasScope(string scope) => User.HasClaim(McpClaims.Scope, scope);

    /// <summary>Throws the MCP error the client sees as a failed tool call.</summary>
    public void RequireScope(string scope)
    {
        if (!HasScope(scope)) throw new McpException($"This access token lacks the scope '{scope}'.");
    }

    public bool AllWorkspaces => User.HasClaim(c => c.Type == McpClaims.AllWorkspaces);

    public bool CanAccess(Guid workspaceId) => AllWorkspaces || User.HasClaim(McpClaims.Workspace, workspaceId.ToString());
}
