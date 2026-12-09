using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>Resource limits of template applications (spec 2026-12-08-docker-resource-limits-design).</summary>
public sealed class DockerResourceLimitsTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly Dictionary<string, string?> Inputs = new() { ["version"] = "18-alpine" };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppsUrl(TestWorkspace ws) => ws.Url(DockerAppEndpoints.Group);
    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");

    private async Task<(TestWorkspace Ws, Guid HostId)> HostAsync() => (await HostWithNameAsync()) is var h ? (h.Ws, h.HostId) : default;

    private async Task<(TestWorkspace Ws, Guid HostId, string HostName)> HostWithNameAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostName = ServerRequests.NewHost("docker");
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host.Id, hostName);
    }

    private static async Task<DockerAppRunDetailResponse> ApplyAsync(TestWorkspace ws, Guid appId)
    {
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Apply, null), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{run.Id}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    /// <summary>
    /// An application deployed before limits existed has every limit null (the migration adds nullable columns), exactly
    /// like one created without limits: an update without <c>limits</c> (an older client) changes nothing, one with limits
    /// marks it "changes not applied", and the next apply writes them to the host.
    /// </summary>
    [Fact]
    public async Task DeployedAppWithoutLimits_UpdateWithLimits_NeedsApply_ThenApplyWritesThemToTheHost()
    {
        var (ws, hostId, hostName) = await HostWithNameAsync();
        var app = await ApiAssert.Success<DockerAppResponse>(await CreateTemplateAsync(ws, hostId, null));
        Assert.Equal(RunStatus.Succeeded, (await ApplyAsync(ws, app.Id)).Run.Status);
        Assert.DoesNotContain("deploy:", api.Docker.Files[hostName][app.ComposeProject], StringComparison.Ordinal);

        var untouched = await ApiAssert.Success<DockerAppResponse>(await UpdateTemplateAsync(ws, app.Id, null));
        Assert.Equal(new DockerResourceLimits(null, null), untouched.Limits);
        Assert.DoesNotContain("deploy:", untouched.Compose, StringComparison.Ordinal);

        var limited = await ApiAssert.Success<DockerAppResponse>(
            await UpdateTemplateAsync(ws, app.Id, new DockerResourceLimits(512, 500, 256, 0, 512, "0")));
        Assert.True(limited.NeedsApply);
        Assert.DoesNotContain("deploy:", api.Docker.Files[hostName][app.ComposeProject], StringComparison.Ordinal); // the host changes only on apply

        Assert.Equal(RunStatus.Succeeded, (await ApplyAsync(ws, app.Id)).Run.Status);
        var onHost = api.Docker.Files[hostName][app.ComposeProject];
        Assert.Contains("memory: \"512m\"", onHost, StringComparison.Ordinal);
        Assert.Contains("cpus: \"0.5\"", onHost, StringComparison.Ordinal);
        Assert.Contains("memswap_limit: \"512m\"", onHost, StringComparison.Ordinal); // no swap = memory + 0
        Assert.Contains("cpuset: \"0\"", onHost, StringComparison.Ordinal);
        Assert.False((await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct))).NeedsApply);
    }

    private static Task<HttpResponseMessage> CreateTemplateAsync(TestWorkspace ws, Guid hostId, DockerResourceLimits? limits) =>
        ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(hostId, "pg", null, null, null, "postgres", Inputs, null, limits),
            TestJson.Options, Ct);

    private static Task<HttpResponseMessage> UpdateTemplateAsync(TestWorkspace ws, Guid appId, DockerResourceLimits? limits) =>
        ws.Client.PutAsJsonAsync(AppUrl(ws, appId), new UpdateDockerAppRequest(null, null, null, Inputs, null, limits), TestJson.Options, Ct);

    [Fact]
    public async Task Create_WithLimits_StoresThem_AndWritesThemIntoTheCompose()
    {
        var (ws, hostId) = await HostAsync();

        var app = await ApiAssert.Success<DockerAppResponse>(await CreateTemplateAsync(ws, hostId, new DockerResourceLimits(512, 500)));

        Assert.Equal(new DockerResourceLimits(512, 500), app.Limits);
        Assert.Contains("memory: \"512m\"", app.Compose, StringComparison.Ordinal);
        Assert.Contains("cpus: \"0.5\"", app.Compose, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_WithoutLimits_HasNone()
    {
        var (ws, hostId) = await HostAsync();

        var app = await ApiAssert.Success<DockerAppResponse>(await CreateTemplateAsync(ws, hostId, null));

        Assert.Equal(new DockerResourceLimits(null, null), app.Limits);
        Assert.DoesNotContain("deploy:", app.Compose, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_ChangesKeepsAndRemovesLimits()
    {
        var (ws, hostId) = await HostAsync();
        var app = await ApiAssert.Success<DockerAppResponse>(await CreateTemplateAsync(ws, hostId, new DockerResourceLimits(512, 500)));

        var changed = await ApiAssert.Success<DockerAppResponse>(await UpdateTemplateAsync(ws, app.Id, new DockerResourceLimits(2048, null)));
        Assert.Equal(new DockerResourceLimits(2048, null), changed.Limits);
        Assert.Contains("memory: \"2048m\"", changed.Compose, StringComparison.Ordinal);
        Assert.DoesNotContain("cpus:", changed.Compose, StringComparison.Ordinal);

        var kept = await ApiAssert.Success<DockerAppResponse>(await UpdateTemplateAsync(ws, app.Id, null));
        Assert.Equal(new DockerResourceLimits(2048, null), kept.Limits);
        Assert.Contains("memory: \"2048m\"", kept.Compose, StringComparison.Ordinal);

        var removed = await ApiAssert.Success<DockerAppResponse>(await UpdateTemplateAsync(ws, app.Id, new DockerResourceLimits(null, null)));
        Assert.Equal(new DockerResourceLimits(null, null), removed.Limits);
        Assert.DoesNotContain("deploy:", removed.Compose, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, null, "limits.memoryLimitMib")]
    [InlineData(1_048_577, null, "limits.memoryLimitMib")]
    [InlineData(null, 5, "limits.cpuLimitMillicores")]
    [InlineData(null, 15, "limits.cpuLimitMillicores")]
    [InlineData(null, 256_010, "limits.cpuLimitMillicores")]
    public async Task Create_LimitOutOfBounds_ReturnsValidationFailed(int? memory, int? cpu, string field)
    {
        var (ws, hostId) = await HostAsync();

        var response = await CreateTemplateAsync(ws, hostId, new DockerResourceLimits(memory, cpu));

        var error = await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.True(error.Details!.ContainsKey(field), string.Join(", ", error.Details.Keys));
    }

    [Theory]
    [InlineData(512, 1024, null, null, "limits.memoryReservationMib")]        // above the limit
    [InlineData(512, 5, null, null, "limits.memoryReservationMib")]
    [InlineData(null, null, 256, null, "limits.memorySwapMib")]               // swap without a memory limit
    [InlineData(512, null, -2, null, "limits.memorySwapMib")]
    [InlineData(512, null, null, 1, "limits.cpuShares")]
    [InlineData(512, null, null, 262_145, "limits.cpuShares")]
    public async Task Create_AdvancedLimitInvalid_ReturnsValidationFailed(int? memory, int? reservation, int? swap, int? shares, string field)
    {
        var (ws, hostId) = await HostAsync();

        var response = await CreateTemplateAsync(ws, hostId, new DockerResourceLimits(memory, null, reservation, swap, shares));

        var error = await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.True(error.Details!.ContainsKey(field), string.Join(", ", error.Details.Keys));
    }

    [Theory]
    [InlineData("0-3,5")]
    [InlineData("0")]
    [InlineData("1,2,3")]
    public async Task Create_ValidCpuset_IsStored(string cpuset)
    {
        var (ws, hostId) = await HostAsync();

        var app = await ApiAssert.Success<DockerAppResponse>(await CreateTemplateAsync(ws, hostId, new DockerResourceLimits(null, null, Cpuset: cpuset)));

        Assert.Equal(cpuset, app.Limits.Cpuset);
        Assert.Contains($"cpuset: \"{cpuset}\"", app.Compose, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("3-1")]
    [InlineData("a")]
    [InlineData("0,")]
    [InlineData("0 - 1")]
    [InlineData("")]
    public async Task Create_BadCpuset_ReturnsValidationFailed(string cpuset)
    {
        var (ws, hostId) = await HostAsync();

        var response = await CreateTemplateAsync(ws, hostId, new DockerResourceLimits(null, null, Cpuset: cpuset));

        var error = await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.True(error.Details!.ContainsKey("limits.cpuset"), string.Join(", ", error.Details.Keys));
    }

    [Fact]
    public async Task Create_AllLimits_RoundTrip()
    {
        var (ws, hostId) = await HostAsync();
        var limits = new DockerResourceLimits(1024, 1500, 512, -1, 512, "0-1");

        var app = await ApiAssert.Success<DockerAppResponse>(await CreateTemplateAsync(ws, hostId, limits));

        Assert.Equal(limits, app.Limits);
        var read = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        Assert.Equal(limits, read.Limits);
    }

    [Theory]
    [InlineData(6, 10)]
    [InlineData(1_048_576, 256_000)]
    public async Task Create_LimitsAtTheBounds_AreAccepted(int memory, int cpu)
    {
        var (ws, hostId) = await HostAsync();

        var app = await ApiAssert.Success<DockerAppResponse>(await CreateTemplateAsync(ws, hostId, new DockerResourceLimits(memory, cpu)));

        Assert.Equal(new DockerResourceLimits(memory, cpu), app.Limits);
    }

    [Fact]
    public async Task ComposeApp_WithLimits_ReturnsTemplateOnly_OnCreateAndUpdate()
    {
        var (ws, hostId) = await HostAsync();
        var limits = new DockerResourceLimits(512, null);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(AppsUrl(ws),
            new CreateDockerAppRequest(hostId, "shop", Compose, null, Limits: new DockerResourceLimits(null, null, Cpuset: "0")),
            TestJson.Options, Ct), HttpStatusCode.BadRequest, DockerAppErrors.Codes.LimitsTemplateOnly);

        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(hostId, "shop", Compose, null, Limits: limits),
            TestJson.Options, Ct), HttpStatusCode.BadRequest, DockerAppErrors.Codes.LimitsTemplateOnly);

        var app = await ApiAssert.Success<DockerAppResponse>(
            await ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(hostId, "shop", Compose, null), TestJson.Options, Ct));
        Assert.Equal(new DockerResourceLimits(null, null), app.Limits);
        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(AppUrl(ws, app.Id), new UpdateDockerAppRequest(Compose, null, Limits: limits),
            TestJson.Options, Ct), HttpStatusCode.BadRequest, DockerAppErrors.Codes.LimitsTemplateOnly);
    }
}
