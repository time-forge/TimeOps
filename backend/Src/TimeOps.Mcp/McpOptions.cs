namespace TimeOps.Mcp;

/// <summary>
/// The MCP endpoint (<c>Mcp</c> section). Off by default. When on, every request must carry
/// <c>Authorization: Bearer &lt;ApiKey&gt;</c>. The static key is a first step: personal access tokens replace it
/// (docs/roadmap.md, "MCP server").
/// </summary>
public sealed class McpOptions
{
    public const string SectionName = "Mcp";

    /// <summary>Shortest accepted key. 32 characters of a random Base64 string is about 192 bits.</summary>
    public const int MinApiKeyLength = 32;

    public const string InvalidMessage =
        "Mcp options are invalid: Mcp:ApiKey (at least 32 characters, no leading or trailing spaces, e.g. `openssl rand -base64 32`) is required when Mcp:Enabled is true.";

    public bool Enabled { get; set; }

    /// <summary>The shared key MCP clients send as a bearer token. Never logged.</summary>
    public string? ApiKey { get; set; }

    public bool IsValid() => !Enabled || ApiKey is { Length: >= MinApiKeyLength } key && key == key.Trim();
}
