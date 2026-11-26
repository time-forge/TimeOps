using System.ComponentModel;
using ModelContextProtocol.Server;

namespace TimeOps.Mcp.Tools;

/// <summary>What <see cref="ServerTools.ServerInfo"/> returns.</summary>
public sealed record McpServerInfo(string Name, string Version, DateTime UtcNow);

/// <summary>The TimeOps server itself (no workspace data). Proves the endpoint, the token and the client setup work.</summary>
[McpServerToolType]
public static class ServerTools
{
    public const string ServerInfoName = "server_info";

    [McpServerTool(Name = ServerInfoName, ReadOnly = true, Idempotent = true)]
    [Description("Name, version and current UTC time of this TimeOps server (a build, deploy and provisioning platform). Use it to check the connection.")]
    public static McpServerInfo ServerInfo(TimeProvider time) =>
        new(McpSetup.ServerName, McpSetup.ServerVersion, time.GetUtcNow().UtcDateTime);
}
