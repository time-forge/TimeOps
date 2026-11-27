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
using TimeOps.Mcp.Tools;

namespace TimeOps.Mcp;

/// <summary>
/// Registers and maps the MCP server (Streamable HTTP, stateless). Any host calls these two methods: today
/// TimeOps.Api, later a host of its own. Tools only use services the host already registered (Application
/// interfaces such as <c>IApiTokenAuthenticator</c>, <see cref="TimeProvider"/>), so this project never references Infra.
/// </summary>
public static class McpSetup
{
    /// <summary>The endpoint path. The Api's UI fallback must not answer under it (Extensions/WebUi.cs).</summary>
    public const string Route = "/mcp";

    public const string ServerName = "TimeOps";

    /// <summary>
    /// Sent to every client at connection (<c>initialize</c>): what TimeOps is, so the model does not guess from the name.
    /// Keep it in step with the tools.
    /// </summary>
    public const string ServerInstructions =
        "TimeOps is a self-hosted build, deploy and provisioning platform (not a time-tracking app). It provisions servers " +
        "over SSH (k3s, firewall, SSH hardening), manages Kubernetes clusters, and deploys applications (Helm charts, plain " +
        "YAML, Git sources) into one namespace of a cluster. Everything lives in workspaces, one per project. You act as the " +
        "user who created the access token, limited to its workspaces and scopes. All tools are read-only.\n" +
        "Two groups of tools. Application tools work on what TimeOps deployed: " +
        $"{ApplicationTools.ListApplicationsName}, {ApplicationTools.GetApplicationStatusName}, {ApplicationPodTools.ListApplicationPodsName}, " +
        $"{ApplicationPodTools.GetApplicationPodLogsName}. Cluster tools see everything on a cluster, deployed by TimeOps or not " +
        $"(system pods, things installed by hand or by other tools): {ClusterTools.ListClustersName}, {ClusterTools.ListClusterResourcesName}, " +
        $"{ClusterTools.GetClusterResourceName}, {ClusterTools.ListClusterEventsName}, {ClusterTools.GetClusterPodLogsName}.\n" +
        $"Choosing: start with {WorkspaceTools.ListWorkspacesName}. If the user names an application, use the application tools. " +
        "If they name a cluster, a namespace, a pod or anything else, or the name is not in " +
        $"{ApplicationTools.ListApplicationsName}, use the cluster tools ({ClusterTools.ListClusterResourcesName} with kind and " +
        "search). When unsure, try the application first, then the cluster. Application results carry the cluster and " +
        $"namespace, so you can switch to {ClusterTools.ListClusterEventsName} for that namespace.\n" +
        "Logs: when there are several pods or containers, show them (name, status, restarts) and ask the user which one to " +
        $"read; with a single one, read it. For a crash-looping container use {ApplicationPodTools.PreviousArgument}=true. Events " +
        "often explain failures (BackOff, ImagePullBackOff, FailedScheduling, OOMKilled). Logs may hold personal data: read " +
        "only what the user asked for. Secret values are never available. If a question needs something no tool does " +
        "(changing, restarting or deploying anything, servers), say so instead of guessing.";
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

        // A scheme of its own: the session cookie never reaches /mcp, and an access token never reaches the rest of the API.
        services.AddSingleton<FailedAuthLimiter>();
        services.AddHttpContextAccessor();
        services.AddScoped<McpCaller>();
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(ApiTokenAuthenticationHandler.SchemeName, configureOptions: null);
        services.AddAuthorizationBuilder()
            .AddPolicy(PolicyName, new AuthorizationPolicyBuilder(ApiTokenAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser()
                .Build());

        services.AddMcpServer(options =>
            {
                options.ServerInfo = new() { Name = ServerName, Version = ServerVersion };
                options.ServerInstructions = ServerInstructions;
            })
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
