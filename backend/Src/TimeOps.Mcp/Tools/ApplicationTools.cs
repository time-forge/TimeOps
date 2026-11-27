using System.ComponentModel;
using ModelContextProtocol.Server;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Entities;

namespace TimeOps.Mcp.Tools;

/// <summary>An application row (no values, YAML or secrets).</summary>
public sealed record McpApplication(
    Guid Id, string Name, string? Cluster, string Namespace, string? Environment, string? Chart, string? Version, int Revision,
    DateTime? LastAppliedAt);

public sealed record McpApplicationList(IReadOnlyList<McpApplication> Items, int Total);

/// <summary>One live object of an application (names and counts only, never data or env values).</summary>
public sealed record McpObjectStatus(
    string Kind, string? Namespace, string Name, bool Managed, string Health, string? Message, string? Ready, string? Status, int? Restarts,
    IReadOnlyList<string> Images);

public sealed record McpLastRun(string Mode, string Status, DateTime? FinishedAt, string? ErrorMessage);

public sealed record McpApplicationStatus(
    McpApplication Application, string Health, bool Truncated, McpLastRun? LastRun, IReadOnlyList<McpObjectStatus> Objects);

[McpServerToolType]
public static class ApplicationTools
{
    public const string ListApplicationsName = "list_applications";
    public const string GetApplicationStatusName = "get_application_status";
    public const string WorkspaceArgument = "workspace";
    public const string ApplicationArgument = "application";

    [McpServerTool(Name = ListApplicationsName, ReadOnly = true, Idempotent = true)]
    [Description("Use first when the user names an application. Lists the applications TimeOps deployed in a workspace (up to 100): id, name, cluster, namespace, environment, chart, version, " +
                 "revision, last apply. Applications are Helm charts or YAML that TimeOps deploys into one namespace of a cluster.")]
    public static async Task<McpApplicationList> ListApplications(
        McpCaller caller, IAppService apps,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Optional text matched against the name or namespace.")] string? search = null,
        CancellationToken ct = default)
    {
        var workspaceId = await caller.RequireWorkspaceAsync(workspace, ApiTokenScopes.McpRead, ct);
        var page = McpCaller.Require(await apps.ListAsync(workspaceId, new AppListRequest(1, Paging.MaxPageSize, null, search), ct));
        return new McpApplicationList(page.Items.Select(ToMcp).ToList(), page.Total);
    }

    [McpServerTool(Name = GetApplicationStatusName, ReadOnly = true, Idempotent = true)]
    [Description("Live status of one application, read from its cluster now: overall health, every object (Deployments, " +
                 "ReplicaSets, Pods, Services, Jobs…) with health, status, ready and restarts, and the last apply run. Use it to " +
                 "answer \"is it working?\" and to find failing pods.")]
    public static async Task<McpApplicationStatus> GetApplicationStatus(
        McpCaller caller, IAppService apps, IAppResourceService resources, IAppRunService runs,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Application name or id, from list_applications.")] string application,
        CancellationToken ct = default)
    {
        var workspaceId = await caller.RequireWorkspaceAsync(workspace, ApiTokenScopes.McpRead, ct);
        var app = await AppLookup.FindAsync(apps, workspaceId, application, ct);
        var tree = McpCaller.Require(await resources.GetTreeAsync(workspaceId, app.Id, ct));
        McpLastRun? lastRun = null;
        if (app.LastRunId is { } runId && await runs.GetAsync(workspaceId, runId, ct) is { IsSuccess: true } run)
            lastRun = new McpLastRun(Label(run.Value.Run.Mode), Label(run.Value.Run.Status), run.Value.Run.FinishedAt, run.Value.Run.ErrorMessage);

        return new McpApplicationStatus(ToMcp(app), Label(tree.Health), tree.Truncated, lastRun,
            tree.Nodes.Select(n => new McpObjectStatus(n.Kind, n.Namespace, n.Name, n.Managed, Label(n.Health), n.HealthMessage, n.Ready,
                n.Status, n.Restarts, n.Images)).ToList());
    }

    /// <summary>Enum values as the Api's JSON writes them (lowercase).</summary>
    internal static string Label<TEnum>(TEnum value) where TEnum : struct, Enum => value.ToString().ToLowerInvariant();

    private static McpApplication ToMcp(AppSummaryResponse a) =>
        new(a.Id, a.Name, a.ClusterName, a.Namespace, a.Environment?.Name, a.Chart, a.Version, a.Revision, a.LastAppliedAt);

    private static McpApplication ToMcp(AppResponse a) =>
        new(a.Id, a.Name, a.ClusterName, a.Namespace, a.Environment?.Name, a.Chart, a.Version, a.Revision, a.LastAppliedAt);
}
