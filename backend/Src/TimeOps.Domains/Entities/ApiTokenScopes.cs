namespace TimeOps.Domains.Entities;

/// <summary>What a personal access token may do. Stored space-separated in <c>api_tokens.scopes</c>.</summary>
public static class ApiTokenScopes
{
    /// <summary>Read status, lists and events through MCP tools.</summary>
    public const string McpRead = "mcp:read";

    /// <summary>Read pod and run logs: application output may hold personal or secret data and goes to an LLM provider.</summary>
    public const string McpLogs = "mcp:logs";

    /// <summary>Reserved for write tools; not offered yet, so a token cannot hold it.</summary>
    public const string McpWrite = "mcp:write";

    public const char Separator = ' ';

    /// <summary>The scopes a user can grant today.</summary>
    public static IReadOnlyList<string> Offered { get; } = [McpRead, McpLogs];

    public static bool IsOffered(string scope) => Offered.Contains(scope);
}
