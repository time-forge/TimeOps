using System.Reflection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using TimeOps.Mcp.Authentication;

namespace TimeOps.Mcp;

/// <summary>
/// Registers and maps the MCP server (Streamable HTTP, stateless). Any host calls these two methods: today
/// TimeOps.Api, later a host of its own. Tools only use services the host already registered (Application
/// interfaces, <see cref="TimeProvider"/>), so this project never references Infra.
/// </summary>
public static class McpSetup
{
    /// <summary>The endpoint path. The Api's UI fallback must not answer under it (Extensions/WebUi.cs).</summary>
    public const string Route = "/mcp";

    public const string ServerName = "TimeOps";
    public const string PolicyName = "Mcp";
    private const string UnknownVersion = "0.0.0";

    public static readonly string ServerVersion =
        typeof(McpSetup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? UnknownVersion;

    public static IServiceCollection AddTimeOpsMcp(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<McpOptions>()
            .Bind(configuration.GetSection(McpOptions.SectionName))
            .Validate(options => options.IsValid(), McpOptions.InvalidMessage)
            .ValidateOnStart();

        // A scheme of its own: the session cookie never reaches /mcp, and the key never reaches the rest of the API.
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, McpApiKeyHandler>(McpApiKeyHandler.SchemeName, configureOptions: null);
        services.AddAuthorizationBuilder()
            .AddPolicy(PolicyName, new AuthorizationPolicyBuilder(McpApiKeyHandler.SchemeName)
                .RequireAuthenticatedUser()
                .Build());

        services.AddMcpServer(options => options.ServerInfo = new() { Name = ServerName, Version = ServerVersion })
            // Stateless: no Mcp-Session-Id kept in memory, so any replica answers any request.
            .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithToolsFromAssembly(typeof(McpSetup).Assembly);

        return services;
    }

    /// <summary>Maps <see cref="Route"/> when <c>Mcp:Enabled</c> is true; otherwise the path does not exist (404).</summary>
    public static IEndpointRouteBuilder MapTimeOpsMcp(this IEndpointRouteBuilder endpoints)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<IOptions<McpOptions>>().Value;
        if (options.Enabled)
            endpoints.MapMcp(Route).RequireAuthorization(PolicyName);
        return endpoints;
    }
}
