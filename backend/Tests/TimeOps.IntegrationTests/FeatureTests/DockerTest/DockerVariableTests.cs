using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.VariableGroups;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Contracts.Variables;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.FeatureTests.VariableTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>`${{ vars.NAME }}` in Docker applications (spec 2026-12-20-workspace-variables-design).</summary>
public sealed class DockerVariableTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Url = "https://api.example.com";
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n    environment:\n      API_URL: ${{ vars.API_URL }}\n";
    private const string Plain = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppsUrl(TestWorkspace ws) => ws.Url(DockerAppEndpoints.Group);
    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");

    private async Task<(TestWorkspace Ws, DockerHostResponse Host, string HostName)> HostAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostName = ServerRequests.NewHost("docker");
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host, hostName);
    }

    private static Task<HttpResponseMessage> PostAppAsync(TestWorkspace ws, Guid hostId, string compose, IReadOnlyList<Guid>? groups = null) =>
        ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(hostId, "shop", compose, null, groups), TestJson.Options, Ct);

    private static async Task<DockerAppResponse> CreateAppAsync(TestWorkspace ws, Guid hostId, string compose, IReadOnlyList<Guid>? groups = null) =>
        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, hostId, compose, groups));

    private static async Task PutAppAsync(TestWorkspace ws, Guid appId, string compose, IReadOnlyList<Guid>? groups = null) =>
        await ApiAssert.Success<DockerAppResponse>(
            await ws.Client.PutAsJsonAsync(AppUrl(ws, appId), new UpdateDockerAppRequest(compose, null, groups), TestJson.Options, Ct));

    private static async Task<DockerAppResponse> GetAppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, appId), Ct));

    private static async Task<DockerAppRunDetailResponse> RunToEndAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode, Guid? fromRunId = null)
    {
        var started = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync(
            $"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}", new StartDockerAppRunRequest(mode, fromRunId), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(
                await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{started.Id}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    [Fact]
    public async Task Apply_VariableInTheEnvFile_ReferenceInCompose()
    {
        var (ws, host, hostName) = await HostAsync();
        await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var app = await CreateAppAsync(ws, host.Id, Compose);
        Assert.Equal(["API_URL"], app.VariableRefs);
        Assert.Empty(app.SecretRefs);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal([new AppliedVariableResponse("API_URL", "default", Url)], done.Variables);
        Assert.Contains("${TIMEOPS_VAR_API_URL}", api.Docker.Files[hostName][app.ComposeProject]);
        Assert.DoesNotContain("vars.API_URL", api.Docker.Files[hostName][app.ComposeProject]);
        Assert.Equal($"TIMEOPS_VAR_API_URL=\"{Url}\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
        var logs = await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{done.Run.Id}/logs"), Ct));
        Assert.Contains(logs, l => l.Text.Contains("API_URL from default", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apply_SameNameSecretAndVariable_TwoEnvLines()
    {
        var (ws, host, hostName) = await HostAsync();
        await VariableRequests.CreateAsync(ws, "API_URL", Url);
        await SecretRequests.CreateAsync(ws, "API_URL", "hidden-value");
        var app = await CreateAppAsync(ws, host.Id, Compose + "      HIDDEN: ${{ secrets.API_URL }}\n");

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal($"TIMEOPS_SECRET_API_URL=\"hidden-value\"\nTIMEOPS_VAR_API_URL=\"{Url}\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
        var compose = api.Docker.Files[hostName][app.ComposeProject];
        Assert.Matches("API_URL: \"?\\$\\{TIMEOPS_VAR_API_URL\\}", compose);
        Assert.Matches("HIDDEN: \"?\\$\\{TIMEOPS_SECRET_API_URL\\}", compose);
        Assert.Equal(Url, Assert.Single(done.Variables).Value);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Apply_HostileValue_EscapedInEnvFile()
    {
        var (ws, host, hostName) = await HostAsync();
        await VariableRequests.CreateAsync(ws, "API_URL", "a\"b$HOME`id`\n#x");
        var app = await CreateAppAsync(ws, host.Id, Compose);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal("TIMEOPS_VAR_API_URL=\"a\\\"b$$HOME`id`\\n#x\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
        Assert.All(api.Docker.Calls.Where(c => c.Host == hostName), c => Assert.DoesNotContain("$HOME`id`", c.Script));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Apply_ConfigContent_StampsTheService_AndAChangedSecretOrVariableChangesTheStamp()
    {
        const string compose = "services:\n  web:\n    image: nginx:1.27\n    configs: [app]\nconfigs:\n  app:\n    content: \"${{ vars.API_URL }} ${{ secrets.KEY }}\"\n";
        var (ws, host, hostName) = await HostAsync();
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var secret = await SecretRequests.CreateAsync(ws, "KEY", "hidden-value");
        var app = await CreateAppAsync(ws, host.Id, compose);
        async Task<string> StampAsync()
        {
            Assert.Equal(RunStatus.Succeeded, (await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply)).Run.Status);
            return Assert.Single(api.Docker.Files[hostName][app.ComposeProject].Split('\n'), l => l.Contains(DockerConfigRollout.Label, StringComparison.Ordinal));
        }

        var first = await StampAsync();
        Assert.Equal(first, await StampAsync());
        Assert.DoesNotContain("hidden-value", first);

        await VariableRequests.PutAsync(ws, variable.Id, Url + "/v2");
        var second = await StampAsync();
        Assert.NotEqual(first, second);

        await SecretRequests.PutAsync(ws, secret.Id, "hidden-other");
        Assert.NotEqual(second, await StampAsync());
        Assert.DoesNotContain(DockerConfigRollout.Label, (await GetAppAsync(ws, app.Id)).Compose); // the saved file stays the user's
    }

    [Fact]
    public async Task Save_UnknownName_400_SuggestsClosest()
    {
        var (ws, host, _) = await HostAsync();
        await VariableRequests.CreateAsync(ws, "API_URL", Url);

        var error = await ApiAssert.Error(await PostAppAsync(ws, host.Id, Compose.Replace("vars.API_URL", "vars.API_ULR")),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.VariableUnknown);

        Assert.Contains("Did you mean API_URL?", error.Message);
    }

    [Fact]
    public async Task Save_HeldOnlyByASecret_IsUnknown()
    {
        var (ws, host, _) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "API_URL");

        await ApiAssert.Error(await PostAppAsync(ws, host.Id, Compose), HttpStatusCode.BadRequest, DockerAppErrors.Codes.VariableUnknown);
    }

    [Fact]
    public async Task Run_VariableDeletedSinceSave_FailsBeforeConnecting()
    {
        var (ws, host, hostName) = await HostAsync();
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var app = await CreateAppAsync(ws, host.Id, Compose);
        var first = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        await PutAppAsync(ws, app.Id, Plain);
        Assert.Equal(HttpStatusCode.NoContent, (await VariableRequests.DeleteAsync(ws, variable.Id)).StatusCode);
        var before = api.Docker.Calls.Count(c => c.Host == hostName);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply, first.Run.Id);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("`API_URL`", done.Run.ErrorMessage);
        Assert.Contains("Nothing was applied", done.Run.ErrorMessage);
        Assert.Equal(before, api.Docker.Calls.Count(c => c.Host == hostName));
    }

    [Fact]
    public async Task Run_GroupScopedSinceSave_Fails()
    {
        var (ws, host, hostName) = await HostAsync();
        var shared = await VariableRequests.GroupAsync(ws, "shared");
        await VariableRequests.CreateAsync(ws, "API_URL", Url, shared.Id);
        var app = await CreateAppAsync(ws, host.Id, Compose, [ws.Id, shared.Id]);
        var first = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        await PutAppAsync(ws, app.Id, Plain, [ws.Id]);
        await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PutAsJsonAsync(ws.Url($"{VariableGroupEndpoints.Group}/{shared.Id}"),
            new UpdateVariableGroupRequest(null, [new VariableGroupScopeRequest(null, "prod-*")]), TestJson.Options, Ct));
        var before = api.Docker.Calls.Count(c => c.Host == hostName);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply, first.Run.Id);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("`shared` have scopes now", done.Run.ErrorMessage);
        Assert.Equal(before, api.Docker.Calls.Count(c => c.Host == hostName));
    }

    [Fact]
    public async Task ValueChange_NeedsApply_UntilApplied()
    {
        var (ws, host, _) = await HostAsync();
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var app = await CreateAppAsync(ws, host.Id, Compose);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        var applied = await GetAppAsync(ws, app.Id);
        Assert.Equal((false, false), (applied.VariablesChanged, applied.NeedsApply));

        await ApiAssert.Success<WorkspaceVariableResponse>(await VariableRequests.PutAsync(ws, variable.Id, Url + "/v2"));
        var changed = await GetAppAsync(ws, app.Id);
        Assert.Equal((true, true), (changed.VariablesChanged, changed.NeedsApply));

        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        var again = await GetAppAsync(ws, app.Id);
        Assert.Equal((false, false), (again.VariablesChanged, again.NeedsApply));
    }

    [Fact]
    public async Task NotDeployed_NeverNeedsApply()
    {
        var (ws, host, _) = await HostAsync();
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var app = await CreateAppAsync(ws, host.Id, Compose);
        Assert.Equal((false, false), (app.VariablesChanged, app.NeedsApply));

        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Uninstall);
        await ApiAssert.Success<WorkspaceVariableResponse>(await VariableRequests.PutAsync(ws, variable.Id, "other"));

        var after = await GetAppAsync(ws, app.Id);
        Assert.Equal((false, false), (after.VariablesChanged, after.NeedsApply));
    }

    [Theory]
    [InlineData("${{ vars.API_URL }}")]
    [InlineData("x${{vars.API_URL}}")]
    public async Task TemplateTextInput_WithVariable_400(string value)
    {
        var (ws, host, _) = await HostAsync();
        await VariableRequests.CreateAsync(ws, "API_URL", Url);

        var error = await ApiAssert.Error(await ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(host.Id, "db", null, null, null,
                "postgres", new Dictionary<string, string?> { ["database"] = value }), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateInputInvalid);

        Assert.Equal(["inputs.database"], error.Details!.Keys);
        Assert.Contains("Variables cannot be used in template inputs yet.", error.Details["inputs.database"].Single());
    }
}
