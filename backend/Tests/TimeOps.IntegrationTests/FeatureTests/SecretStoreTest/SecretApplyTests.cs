using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Secrets;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Secrets;
using SecretApplyItem = TimeOps.Domains.Entities.SecretApplyItem;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;

/// <summary>"Save and apply": the applications using a secret re-run their last successful apply, one at a time per cluster.</summary>
public sealed class SecretApplyTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);
    private const string NewValue = "second-value-2";

    private sealed record Seeded(TestWorkspace Ws, Guid SecretId);

    private sealed record Deployed(Guid AppId, string Ns, Guid RunId);

    private async Task<Seeded> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        return new Seeded(ws, (await SecretRequests.CreateAsync(ws, "DB_PASSWORD", "first-value-1")).Id);
    }

    private static async Task<Guid> ClusterAsync(Seeded s) => (await ClusterRequests.CreateAsync(s.Ws, "c-" + Guid.NewGuid().ToString("N")[..8])).Id;

    private static string SecretYaml(string marker) =>
        "apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { P: \"${{ secrets.DB_PASSWORD }}\", M: \"" + marker + "\" }";

    private static Task<AppResponse> CreateAppAsync(Seeded s, Guid clusterId, string name, string ns, string yaml) =>
        AppTests.CreateAsync(s.Ws, new CreateAppRequest(clusterId, name, ns, AppSourceType.Yaml, null, null, null, null, yaml, false, false, null));

    /// <summary>An application using the secret, applied once successfully.</summary>
    private static async Task<Deployed> DeployedAsync(Seeded s, Guid clusterId, string name)
    {
        var ns = "ns-" + Guid.NewGuid().ToString("N")[..12];
        var app = await CreateAppAsync(s, clusterId, name, ns, SecretYaml("1"));
        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);
        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        return new Deployed(app.Id, ns, done.Run.Id);
    }

    private static Task<HttpResponseMessage> PostApplyAsync(Seeded s, params Guid[] appIds) =>
        s.Ws.Client.PostAsJsonAsync(SecretRequests.Url(s.Ws, $"/{s.SecretId}{SecretEndpoints.ApplySuffix}"), new ApplySecretRequest(appIds),
            TestJson.Options, Ct);

    private static async Task<List<SecretApplyResultResponse>> ApplyAsync(Seeded s, params Guid[] appIds) =>
        await ApiAssert.Success<List<SecretApplyResultResponse>>(await PostApplyAsync(s, appIds));

    private static async Task SetValueAsync(Seeded s) =>
        await ApiAssert.Success<WorkspaceSecretResponse>(await SecretRequests.PutAsync(s.Ws, s.SecretId, NewValue));

    private static async Task<IReadOnlyList<AppRunResponse>> RunsAsync(TestWorkspace ws, Guid appId) =>
        (await ApiAssert.Success<PagedResponse<AppRunResponse>>(await ws.Client.GetAsync(ws.Url($"{AppRunEndpoints.Group}?appId={appId}"), Ct))).Items;

    /// <summary>Waits for a run of <paramref name="appId"/> other than <paramref name="known"/> to finish.</summary>
    private static async Task<AppRunDetailResponse> NextRunAsync(TestWorkspace ws, Guid appId, params Guid[] known)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            if ((await RunsAsync(ws, appId)).FirstOrDefault(r => !known.Contains(r.Id)) is { } run) return await AppRunTests.WaitForEndAsync(ws, run.Id);
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"No new run of application {appId}.");
            await Task.Delay(100, Ct); // polling for the sequencer, not a timing assertion
        }
    }

    private string? LiveValue(string ns, string key) =>
        api.Kube.Objects.TryGetValue($"/api/v1/namespaces/{ns}/secrets/db", out var obj) && (string?)obj["data"]?[key] is { } b64
            ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64))
            : null;

    [Fact]
    public async Task Apply_TwoAppsSameCluster_SecondStartsAfterFirstEnds()
    {
        var s = await SeedAsync();
        var cluster = await ClusterAsync(s);
        var a = await DeployedAsync(s, cluster, "a");
        var b = await DeployedAsync(s, cluster, "b");
        await SetValueAsync(s);
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);

        var results = await ApplyAsync(s, a.AppId, b.AppId);
        await reached;

        Assert.Equal([SecretApplyItemStatus.Started, SecretApplyItemStatus.Pending], results.Select(r => r.Status));
        Assert.Single(await RunsAsync(s.Ws, b.AppId));
        release.SetResult();
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(s.Ws, results[0].RunId!.Value)).Run.Status);
        var second = await NextRunAsync(s.Ws, b.AppId, b.RunId);
        Assert.Equal(RunStatus.Succeeded, second.Run.Status);
        Assert.Equal(NewValue, LiveValue(a.Ns, "P"));
        Assert.Equal(NewValue, LiveValue(b.Ns, "P"));
    }

    [Fact]
    public async Task Apply_AppsOnTwoClusters_RunInParallel()
    {
        var s = await SeedAsync();
        var a = await DeployedAsync(s, await ClusterAsync(s), "a");
        var b = await DeployedAsync(s, await ClusterAsync(s), "b");
        await SetValueAsync(s);
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);

        var results = await ApplyAsync(s, a.AppId, b.AppId);
        await reached;
        release.SetResult();

        Assert.Equal([SecretApplyItemStatus.Started, SecretApplyItemStatus.Started], results.Select(r => r.Status));
        foreach (var result in results)
            Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(s.Ws, result.RunId!.Value)).Run.Status);
    }

    [Fact]
    public async Task Apply_NeverApplied_IsSkipped()
    {
        var s = await SeedAsync();
        var app = await CreateAppAsync(s, await ClusterAsync(s), "fresh", "apps", SecretYaml("1"));

        var result = Assert.Single(await ApplyAsync(s, app.Id));

        Assert.Equal(SecretApplyItemStatus.Skipped, result.Status);
        Assert.Null(result.RunId);
        Assert.Contains("never applied", result.Reason, StringComparison.Ordinal);
        Assert.Empty(await RunsAsync(s.Ws, app.Id));
    }

    [Fact]
    public async Task Apply_UnrelatedOrUnknownApp_IsSkipped()
    {
        var s = await SeedAsync();
        var other = await CreateAppAsync(s, await ClusterAsync(s), "other", "apps", AppRunTests.ConfigMap());

        var results = await ApplyAsync(s, other.Id, Guid.CreateVersion7());

        Assert.All(results, r => Assert.Equal(SecretApplyItemStatus.Skipped, r.Status));
        Assert.Contains("does not use", results[0].Reason, StringComparison.Ordinal);
        Assert.Contains("not found", results[1].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_LastApplyFailed_UsesLastSuccessfulSnapshot()
    {
        var s = await SeedAsync();
        var a = await DeployedAsync(s, await ClusterAsync(s), "a");
        await UpdateYamlAsync(s, a.AppId, SecretYaml("2"));
        api.Renderer.FailNext("render failed on purpose");
        var failed = await AppRunTests.RunAsync(s.Ws, a.AppId, AppRunMode.Apply);
        Assert.Equal(RunStatus.Failed, failed.Run.Status);
        await SetValueAsync(s);

        var result = Assert.Single(await ApplyAsync(s, a.AppId));
        var done = await AppRunTests.WaitForEndAsync(s.Ws, result.RunId!.Value);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains("M: \"1\"", done.Snapshot.Yaml, StringComparison.Ordinal);
        Assert.Equal("1", LiveValue(a.Ns, "M"));
        Assert.Equal(NewValue, LiveValue(a.Ns, "P"));
    }

    [Fact]
    public async Task Apply_UnappliedYamlEdit_NotShipped()
    {
        var s = await SeedAsync();
        var a = await DeployedAsync(s, await ClusterAsync(s), "a");
        await UpdateYamlAsync(s, a.AppId, SecretYaml("edited"));
        await SetValueAsync(s);

        var result = Assert.Single(await ApplyAsync(s, a.AppId));
        var done = await AppRunTests.WaitForEndAsync(s.Ws, result.RunId!.Value);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal("1", LiveValue(a.Ns, "M"));
        Assert.Equal(NewValue, LiveValue(a.Ns, "P"));
    }

    private static async Task UpdateYamlAsync(Seeded s, Guid appId, string yaml) =>
        await ApiAssert.Success<AppResponse>(await s.Ws.Client.PutAsJsonAsync(s.Ws.Url($"{AppEndpoints.Group}/{appId}"),
            new UpdateAppRequest(AppSourceType.Yaml, null, null, null, null, yaml, false, false, null), TestJson.Options, Ct));

    [Fact]
    public async Task Apply_RestartBetween_Resumes()
    {
        var s = await SeedAsync();
        var cluster = await ClusterAsync(s);
        var a = await DeployedAsync(s, cluster, "a");
        await SetValueAsync(s);
        // As if the Api stopped after storing the request: a pending item nobody started yet.
        using (var scope = api.Services.CreateScope())
        {
            var secrets = scope.ServiceProvider.GetRequiredService<IWorkspaceSecretRepository>();
            secrets.AddApplyItem(new SecretApplyItem(s.Ws.Id, s.SecretId, a.AppId, cluster, a.RunId, 0, "tester", DateTime.UtcNow));
            await secrets.SaveChangesAsync(Ct);
        }

        var resumed = await NextRunAsync(s.Ws, a.AppId, a.RunId);

        Assert.Equal(RunStatus.Succeeded, resumed.Run.Status);
        Assert.Equal(NewValue, LiveValue(a.Ns, "P"));
    }

    [Fact]
    public async Task ManualStart_DuringSequence_IsClusterBusy()
    {
        var s = await SeedAsync();
        var cluster = await ClusterAsync(s);
        var a = await DeployedAsync(s, cluster, "a");
        var b = await DeployedAsync(s, cluster, "b");
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);
        var results = await ApplyAsync(s, a.AppId, b.AppId);
        await reached;

        await ApiAssert.Error(await AppRunTests.PostStartAsync(s.Ws, b.AppId, AppRunMode.Apply), HttpStatusCode.Conflict, AppErrors.Codes.ClusterBusy);

        release.SetResult();
        await AppRunTests.WaitForEndAsync(s.Ws, results[0].RunId!.Value);
        Assert.Equal(RunStatus.Succeeded, (await NextRunAsync(s.Ws, b.AppId, b.RunId)).Run.Status);
    }

    [Fact]
    public async Task Apply_OneFails_OthersContinue()
    {
        var s = await SeedAsync();
        var cluster = await ClusterAsync(s);
        var a = await DeployedAsync(s, cluster, "a");
        var b = await DeployedAsync(s, cluster, "b");
        await SetValueAsync(s);
        api.Renderer.FailNext("render failed on purpose");

        var results = await ApplyAsync(s, a.AppId, b.AppId);

        Assert.Equal(RunStatus.Failed, (await AppRunTests.WaitForEndAsync(s.Ws, results[0].RunId!.Value)).Run.Status);
        Assert.Equal(RunStatus.Succeeded, (await NextRunAsync(s.Ws, b.AppId, b.RunId)).Run.Status);
        Assert.Equal(NewValue, LiveValue(b.Ns, "P"));
    }

    [Fact]
    public async Task Apply_UnknownSecret_IsNotFound_EmptyList_IsBadRequest()
    {
        var s = await SeedAsync();

        await ApiAssert.Error(await PostApplyAsync(s with { SecretId = Guid.CreateVersion7() }, Guid.CreateVersion7()), HttpStatusCode.NotFound,
            SecretErrors.Codes.NotFound);
        await ApiAssert.Error(await PostApplyAsync(s), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Apply_StartThrows_ItemSkipped_OtherClusterStarts()
    {
        var s = await SeedAsync();
        var broken = await DeployedAsync(s, await ClusterAsync(s), "broken");
        var fine = await DeployedAsync(s, await ClusterAsync(s), "fine");
        await SetValueAsync(s);
        api.ThrowOnStart[broken.AppId] = true;
        try
        {
            var results = await ApplyAsync(s, broken.AppId, fine.AppId);

            Assert.Equal(SecretApplyItemStatus.Skipped, results[0].Status);
            Assert.Contains("could not start", results[0].Reason, StringComparison.Ordinal);
            Assert.Equal(SecretApplyItemStatus.Started, results[1].Status);
            Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(s.Ws, results[1].RunId!.Value)).Run.Status);
        }
        finally
        {
            api.ThrowOnStart.TryRemove(broken.AppId, out _);
        }
    }
}
