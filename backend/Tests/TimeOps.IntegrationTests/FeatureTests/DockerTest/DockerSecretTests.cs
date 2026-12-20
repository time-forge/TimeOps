using System.Net;
using System.Net.Http.Json;
using System.Text;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.VariableGroups;
using TimeOps.Application.Features.Secrets;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.VariableGroups;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>`${{ secrets.NAME }}` in Docker applications (spec 2026-12-04-docker-secrets-design).</summary>
public sealed class DockerSecretTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    /// <summary>A quote and $: must reach the env file escaped and never appear in a script or a log (newlines: engine tests).</summary>
    private const string Value = "p\"a$$w-ord";
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n    environment:\n      DB_PASSWORD: ${{ secrets.DB_PASSWORD }}\n      LITERAL: \"$${{ not.a.secret }}\"\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppsUrl(TestWorkspace ws) => ws.Url(DockerAppEndpoints.Group);
    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");
    private static string GroupsUrl(TestWorkspace ws, string suffix = "") => ws.Url(VariableGroupEndpoints.Group + suffix);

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

    private static async Task<DockerAppRunDetailResponse> RunToEndAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode)
    {
        var started = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync(
            $"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}", new StartDockerAppRunRequest(mode), TestJson.Options, Ct));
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
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Apply_ResolvesSecretIntoTheEnvFile_NeverIntoScriptsOrLogs()
    {
        var (ws, host, hostName) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "DB_PASSWORD", Value);
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, Compose));
        Assert.Equal(["DB_PASSWORD"], app.SecretRefs);
        Assert.Equal([ws.Id], app.VariableGroupIds);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(1, done.SecretVersions["DB_PASSWORD"]);
        Assert.Equal("default", done.VariableGroups["DB_PASSWORD"]);
        var hostCompose = api.Docker.Files[hostName][app.ComposeProject];
        Assert.Contains("${TIMEOPS_SECRET_DB_PASSWORD}", hostCompose);
        Assert.Contains("$${{ not.a.secret }}", hostCompose); // compose reads $$ as a literal $
        Assert.Equal("TIMEOPS_SECRET_DB_PASSWORD=\"p\\\"a$$$$w-ord\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
        Assert.All(api.Docker.Calls.Where(c => c.Host == hostName), c => Assert.DoesNotContain(Value, c.Script));
        Assert.All(api.Docker.Calls.Where(c => c.Host == hostName),
            c => Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(Value)), c.Script));
        var logs = await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{done.Run.Id}/logs"), Ct));
        Assert.Contains(logs, l => l.Text.Contains("DB_PASSWORD (v1) from default", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Text.StartsWith("env:", StringComparison.Ordinal) && l.Text.Contains("****", StringComparison.Ordinal));
        Assert.DoesNotContain(logs, l => l.Text.Contains(Value, StringComparison.Ordinal));

        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Uninstall);
        Assert.False(api.Docker.EnvFiles[hostName].ContainsKey("shop"));
    }

    [Fact]
    public async Task Create_UnknownSecret_ReturnsSuggestion_AndMalformedReference_IsInvalid()
    {
        var (ws, host, _) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "DB_PASSWORD");

        var error = await ApiAssert.Error(await PostAppAsync(ws, host.Id, Compose.Replace("DB_PASSWORD }}", "DB_PASWORD }}")),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.SecretUnknown);
        Assert.Contains("DB_PASSWORD", error.Message);
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, Compose.Replace("secrets.DB_PASSWORD", "secret.db-password")),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, Compose, [Guid.NewGuid()]), HttpStatusCode.BadRequest,
            DockerAppErrors.Codes.VariableGroupUnknown);
    }

    [Fact]
    public async Task Groups_WithScopes_CannotBeAttached_AndAttachedGroupsStayUnscopedAndCannotBeDeleted()
    {
        var (ws, host, _) = await HostAsync();
        var scoped = await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PostAsJsonAsync(GroupsUrl(ws),
            new CreateVariableGroupRequest("prod-only", null, [new VariableGroupScopeRequest(null, "prod-*")]), TestJson.Options, Ct));
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "services:\n  web:\n    image: nginx\n", [ws.Id, scoped.Id]),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.VariableGroupScoped);

        var shared = await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PostAsJsonAsync(GroupsUrl(ws),
            new CreateVariableGroupRequest("shared", null, null), TestJson.Options, Ct));
        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "services:\n  web:\n    image: nginx\n", [ws.Id, shared.Id]));

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(GroupsUrl(ws, $"/{shared.Id}"),
                new UpdateVariableGroupRequest(null, [new VariableGroupScopeRequest(null, "*")]), TestJson.Options, Ct),
            HttpStatusCode.Conflict, VariableGroupErrors.Codes.ScopeExcludesApps);
        var inUse = await ApiAssert.Error(await ws.Client.DeleteAsync(GroupsUrl(ws, $"/{shared.Id}"), Ct), HttpStatusCode.Conflict,
            VariableGroupErrors.Codes.InUse);
        Assert.Contains("shop", inUse.Message);
    }

    [Fact]
    public async Task DeleteSecret_UsedByADockerApp_ReturnsConflict()
    {
        var (ws, host, _) = await HostAsync();
        var secret = await SecretRequests.CreateAsync(ws, "DB_PASSWORD");
        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, Compose));

        var error = await ApiAssert.Error(await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{secret.Id}"), Ct), HttpStatusCode.Conflict,
            SecretErrors.Codes.InUse);

        Assert.Contains("shop", error.Message);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Apply_WithCarriageReturnInAValue_FailsBeforeTouchingTheHost()
    {
        var (ws, host, hostName) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "DB_PASSWORD", "line1\r\nline2");
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, Compose));
        var before = api.Docker.Calls.Count(c => c.Host == hostName);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("carriage return", done.Run.ErrorMessage);
        Assert.Equal(before, api.Docker.Calls.Count(c => c.Host == hostName));
    }
}
