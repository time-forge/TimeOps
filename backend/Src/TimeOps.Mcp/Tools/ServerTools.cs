using System.ComponentModel;
using ModelContextProtocol.Server;

namespace TimeOps.Mcp.Tools;

/// <summary>What <see cref="ServerTools.ServerInfo"/> returns.</summary>
public sealed record McpServerInfo(string Name, string Version, DateTime UtcNow);

/// <summary>Sample tools that touch no data: they prove the endpoint, the key and the client setup work.</summary>
[McpServerToolType]
public static class ServerTools
{
    public const string ServerInfoName = "server_info";
    public const string PingName = "ping";

    [McpServerTool(Name = ServerInfoName, ReadOnly = true, Idempotent = true)]
    [Description("Name and version of this TimeOps server, and its current UTC time.")]
    public static McpServerInfo ServerInfo(TimeProvider time) =>
        new(McpSetup.ServerName, McpSetup.ServerVersion, time.GetUtcNow().UtcDateTime);

    [McpServerTool(Name = PingName, ReadOnly = true, Idempotent = true)]
    [Description("Returns the message unchanged. Use it to check that the TimeOps MCP server answers.")]
    public static string Ping([Description("Any text; it comes back as is.")] string message) => message;
}
