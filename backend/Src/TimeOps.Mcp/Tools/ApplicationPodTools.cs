using System.ComponentModel;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;

namespace TimeOps.Mcp.Tools;

/// <summary>A Pod of an application, for choosing which logs to read.</summary>
public sealed record McpPod(
    string Name, string? Namespace, string? Status, string? Ready, int? Restarts, string Health, DateTime? CreatedAt,
    IReadOnlyList<string> Containers, IReadOnlyList<string> InitContainers);

/// <summary>
/// Pods of one application and their logs. Only pods in the application's live tree: cluster and namespace come from
/// the application, so no other or system pod is reachable. Logs are never stored or written to TimeOps' logs.
/// </summary>
[McpServerToolType]
public static class ApplicationPodTools
{
    public const string ListApplicationPodsName = "list_application_pods";
    public const string GetApplicationPodLogsName = "get_application_pod_logs";
    public const string PodArgument = "pod";
    public const string ContainerArgument = "container";
    public const string TailLinesArgument = "tailLines";
    public const string SinceMinutesArgument = "sinceMinutes";
    public const string PreviousArgument = "previous";

    public const int DefaultTailLines = 200;
    public const int MaxTailLines = 1000;
    public const int MaxSinceMinutes = 30 * 24 * 60;
    public const int MaxOutputBytes = 64 * 1024;
    public const string CutLine = "[earlier output cut: showing the last 64 KiB]";
    public const string TailLinesMessage = "tailLines must be between 1 and 1000.";
    public const string SinceMinutesMessage = "sinceMinutes must be between 1 and 43200 (30 days).";
    private const string PodKind = "Pod";

    public static string ChooseContainerMessage(string pod, IReadOnlyList<string> containers, IReadOnlyList<string> initContainers) =>
        $"Pod '{pod}' has several containers: choose one with the container argument. Containers: {string.Join(", ", containers)}" +
        (initContainers.Count == 0 ? "." : $"; init containers: {string.Join(", ", initContainers)}.");

    public static string PodNotInApplicationMessage(string pod, string application, IReadOnlyList<string> pods) =>
        $"Pod '{pod}' is not part of application '{application}'. " +
        (pods.Count == 0 ? "The application has no pods right now." : $"Its pods: {string.Join(", ", pods)}.");

    [McpServerTool(Name = ListApplicationPodsName, ReadOnly = true, Idempotent = true)]
    [Description("Use when the user names an application deployed by TimeOps (from list_applications). Lists that " +
                 "application's pods, read from its cluster now: name, namespace, status, ready, restarts, health, age, containers " +
                 "and init containers. Show them and ask the user which pod to read when there are several. For pods not deployed " +
                 "by TimeOps use list_cluster_resources.")]
    public static async Task<IReadOnlyList<McpPod>> ListPods(
        McpCaller caller, IAppService apps, IAppResourceService resources,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Application name or id, from list_applications.")] string application,
        CancellationToken ct = default)
    {
        var workspaceId = await caller.RequireWorkspaceAsync(workspace, ApiTokenScopes.McpRead, ct);
        var app = await AppLookup.FindAsync(apps, workspaceId, application, ct);
        return (await PodsAsync(resources, workspaceId, app, ct))
            .Select(p => new McpPod(p.Name, p.Namespace, p.Status, p.Ready, p.Restarts, ApplicationTools.Label(p.Health), p.CreatedAt,
                p.Containers, p.InitContainers))
            .ToList();
    }

    [McpServerTool(Name = GetApplicationPodLogsName, ReadOnly = true, Idempotent = true)]
    [Description("Use for a pod of a TimeOps application (from list_application_pods). Reads the last lines of one " +
                 "container's log. For any other pod use get_cluster_pod_logs. The pod must belong to the application; get its name " +
                 "from list_application_pods. For a crash-looping container, previous=true shows the log of the run that crashed. Log output " +
                 "is what the application prints and may hold personal data: read only what the user asked for.")]
    public static async Task<string> GetPodLogs(
        McpCaller caller, IAppService apps, IAppResourceService resources, IPodLogService logs,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Application name or id, from list_applications.")] string application,
        [Description("Kubernetes pod name, from list_application_pods.")] string pod,
        [Description("Container or init container name, from list_application_pods; required when the pod has several.")] string? container = null,
        [Description("Lines from the end, 1–1000 (default 200).")] int tailLines = DefaultTailLines,
        [Description("Only lines from the last N minutes, 1–43200.")] int? sinceMinutes = null,
        [Description("true: the previous run of the container (after a crash or restart).")] bool previous = false,
        CancellationToken ct = default)
    {
        var workspaceId = await caller.RequireWorkspaceAsync(workspace, ApiTokenScopes.McpLogs, ct);
        CheckLimits(tailLines, sinceMinutes);
        var app = await AppLookup.FindAsync(apps, workspaceId, application, ct);
        var pods = await PodsAsync(resources, workspaceId, app, ct);
        var name = pod?.Trim() ?? "";
        var node = pods.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal))
                   ?? throw new McpException(PodNotInApplicationMessage(name, app.Name, pods.Select(p => p.Name).ToList()));
        var chosen = string.IsNullOrWhiteSpace(container) ? null : container.Trim();
        var all = node.Containers.Concat(node.InitContainers).ToList();
        if (chosen is null ? all.Count > 1 : !all.Contains(chosen, StringComparer.Ordinal))
            throw new McpException(ChooseContainerMessage(name, node.Containers, node.InitContainers));

        // A chart may put objects outside the application's namespace: read the pod where the tree found it.
        var text = McpCaller.Require(await logs.ReadAsync(workspaceId, app.ClusterId, node.Namespace ?? app.Namespace, name,
            new PodLogRequest(chosen, tailLines, sinceMinutes * 60, previous, Timestamps: true), ct)).Text;
        return KeepEnd(text);
    }

    private static async Task<IReadOnlyList<AppResourceNodeResponse>> PodsAsync(IAppResourceService resources, Guid workspaceId,
        AppResponse app, CancellationToken ct) =>
        McpCaller.Require(await resources.GetTreeAsync(workspaceId, app.Id, ct)).Nodes
            .Where(n => n.Kind == PodKind && n.Uid is not null).ToList();

    /// <summary>Shared with the cluster log tool.</summary>
    internal static void CheckLimits(int tailLines, int? sinceMinutes)
    {
        if (tailLines is < 1 or > MaxTailLines) throw new McpException(TailLinesMessage);
        if (sinceMinutes is < 1 or > MaxSinceMinutes) throw new McpException(SinceMinutesMessage);
    }

    /// <summary>At most <see cref="MaxOutputBytes"/> of the end (the crash is at the end), cut at a line start.</summary>
    internal static string KeepEnd(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= MaxOutputBytes) return text;
        var tail = Encoding.UTF8.GetString(bytes, bytes.Length - MaxOutputBytes, MaxOutputBytes);
        var lineStart = tail.IndexOf('\n');
        return CutLine + "\n" + (lineStart >= 0 ? tail[(lineStart + 1)..] : tail);
    }
}
