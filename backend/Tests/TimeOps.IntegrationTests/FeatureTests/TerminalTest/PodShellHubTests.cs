using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Hubs;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Terminal;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.TerminalTest;

public sealed class PodShellHubTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<(TestWorkspace Ws, Guid ClusterId, string Ns)> ClusterAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        return (ws, (await ClusterRequests.ImportAsync(ws)).Id, Ns());
    }

    /// <summary>A pod with containers <c>app</c> and <c>sidecar</c>; <paramref name="sidecarState"/> is its state.</summary>
    private void PutPod(string ns, string name, string phase = "Running", string sidecarState = "running: {}", string annotations = "{}") =>
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/{name}", $$"""
            apiVersion: v1
            kind: Pod
            metadata: { name: {{name}}, namespace: {{ns}}, uid: u-{{name}}, annotations: {{annotations}} }
            spec: { containers: [{ name: app, image: web:1 }, { name: sidecar, image: s:1 }] }
            status:
              phase: {{phase}}
              containerStatuses:
                - { name: app, ready: true, state: { running: {} } }
                - { name: sidecar, ready: false, state: { {{sidecarState}} } }
            """);

    private async Task<List<AuditEvent>> AuditAsync(Guid workspaceId, string targetKey)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        return await db.Set<AuditEvent>().AsNoTracking()
            .Where(e => e.WorkspaceId == workspaceId && e.TargetKey == targetKey).ToListAsync(Ct);
    }

    private FakePodShell ShellOf(string ns, string pod) =>
        api.PodShells.Opened.Last(o => o.Target.Namespace == ns && o.Target.Pod == pod).Shell;

    [Fact]
    public async Task OpenPod_DefaultContainer_ShowsPromptEchoesAndAudits()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-1");
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, ns, "web-1", columns: 100, rows: 30);

        Assert.Null(opened.ErrorCode);
        var id = opened.SessionId!.Value;
        await client.WaitForOutputAsync(id, FakePodShell.Prompt("app"));
        await client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "ls\r", Ct);
        await client.WaitForOutputAsync(id, "ls\r");
        await client.Hub.InvokeAsync(nameof(TerminalHub.Resize), id, 120, 40, Ct);
        var shell = ShellOf(ns, "web-1");
        Assert.Equal([(100, 30), (120, 40)], shell.Sizes);

        var audit = Assert.Single(await AuditAsync(ws.Id, $"Pod/{ns}/web-1"));
        Assert.Equal(AuditActions.PodExec, audit.Action);
        Assert.Equal(TimeOpsApiFactory.AdminEmail, audit.ActorName);
        Assert.Contains("\"app\"", audit.Details, StringComparison.Ordinal);
        Assert.DoesNotContain("ls", audit.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenPod_DefaultContainerAnnotation_IsUsed()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-2", annotations: "{ kubectl.kubernetes.io/default-container: sidecar }");
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, ns, "web-2");

        await client.WaitForOutputAsync(opened.SessionId!.Value, FakePodShell.Prompt("sidecar"));
    }

    [Fact]
    public async Task Exit_ClosesWithReasonExited_AndDisposesShell()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-3");
        await using var client = await TerminalHubClient.ConnectAsync(api);
        var id = (await client.OpenPodAsync(ws, clusterId, ns, "web-3")).SessionId!.Value;
        await client.WaitForOutputAsync(id, FakePodShell.Prompt("app"));

        await client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, FakePodShell.ExitInput, Ct);

        Assert.Equal(TerminalCloseReasons.Exited, await client.Closed(id).Task.WaitAsync(TimeSpan.FromSeconds(20), Ct));
        Assert.True(ShellOf(ns, "web-3").Disposed);
    }

    [Fact]
    public async Task Close_DisposesShell()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-4");
        await using var client = await TerminalHubClient.ConnectAsync(api);
        var id = (await client.OpenPodAsync(ws, clusterId, ns, "web-4")).SessionId!.Value;

        await client.Hub.InvokeAsync(nameof(TerminalHub.Close), id, Ct);

        Assert.Equal(TerminalCloseReasons.Closed, await client.Closed(id).Task.WaitAsync(TimeSpan.FromSeconds(20), Ct));
        Assert.True(ShellOf(ns, "web-4").Disposed);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherConnection_CannotUsePodSession()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-5");
        await using var client = await TerminalHubClient.ConnectAsync(api);
        await using var other = await TerminalHubClient.ConnectAsync(api);
        var id = (await client.OpenPodAsync(ws, clusterId, ns, "web-5")).SessionId!.Value;

        var error = await Assert.ThrowsAsync<HubException>(() => other.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "ls\r", Ct));

        Assert.Contains(TerminalErrors.Codes.SessionNotFound, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecFailed_ShowsTheMessage_ThenCloses()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, FakePodShellOpener.NoShellPod);
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var id = (await client.OpenPodAsync(ws, clusterId, ns, FakePodShellOpener.NoShellPod)).SessionId!.Value;

        Assert.Equal(TerminalCloseReasons.Exited, await client.Closed(id).Task.WaitAsync(TimeSpan.FromSeconds(20), Ct));
        Assert.Contains(FakePodShellOpener.NoShellMessage, client.Output(id), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenPod_PodPending_ReturnsNotRunning()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-6", phase: "Pending");
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, ns, "web-6");

        Assert.Equal((null, TerminalErrors.Codes.PodNotRunning), (opened.SessionId, opened.ErrorCode));
    }

    [Fact]
    public async Task OpenPod_ContainerWaiting_ReturnsNotRunning()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-7", sidecarState: "waiting: { reason: CrashLoopBackOff }");
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, ns, "web-7", "sidecar");

        Assert.Equal(TerminalErrors.Codes.ContainerNotRunning, opened.ErrorCode);
        Assert.Contains("sidecar", opened.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenPod_UnknownContainer_ReturnsContainerNotFound()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        PutPod(ns, "web-8");
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, ns, "web-8", "nope");

        Assert.Equal(TerminalErrors.Codes.ContainerNotFound, opened.ErrorCode);
    }

    [Fact]
    public async Task OpenPod_MissingPod_ReturnsNotFound_AndNoAudit()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, ns, "ghost");

        Assert.Equal(ClusterResourceErrors.Codes.NotFound, opened.ErrorCode);
        Assert.Empty(await AuditAsync(ws.Id, $"Pod/{ns}/ghost"));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OpenPod_ClusterOfAnotherWorkspace_ReturnsNotFound()
    {
        var (_, clusterId, ns) = await ClusterAsync();
        var other = await TestWorkspace.CreateAsync(api);
        PutPod(ns, "web-9");
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(other, clusterId, ns, "web-9");

        Assert.Equal(ClusterErrors.Codes.NotFound, opened.ErrorCode);
    }

    [Fact]
    public async Task OpenPod_NoNamespace_ReturnsNamespaceRequired()
    {
        var (ws, clusterId, _) = await ClusterAsync();
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, " ", "web");

        Assert.Equal(ClusterResourceErrors.Codes.NamespaceRequired, opened.ErrorCode);
    }

    [Fact]
    public async Task OpenPod_InvalidSize_ReturnsValidationError()
    {
        var (ws, clusterId, ns) = await ClusterAsync();
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenPodAsync(ws, clusterId, ns, "web", columns: 0);

        Assert.Equal(TerminalErrors.Codes.InvalidSize, opened.ErrorCode);
    }
}
