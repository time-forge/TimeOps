namespace TimeOps.Mcp.Authentication;

/// <summary>Claims an access token adds to the user's principal on <c>/mcp</c>.</summary>
public static class McpClaims
{
    public const string TokenId = "timeops:token_id";
    public const string Scope = "timeops:scope";
    public const string Workspace = "timeops:workspace";
    public const string AllWorkspaces = "timeops:all_workspaces";
}
