using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Environments;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.EnvironmentTest.EnvironmentRequests;
using DockerAppRunMode = TimeOps.Contracts.Docker.DockerAppRunMode;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;

/// <summary>Docker applications: uninstall and protected environments, checked by the services.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class DockerAccessTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private const string Prod = "prod";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}");

    private static async Task<DockerAppResponse> AppAsync(TestWorkspace ws, Guid? environmentId)
    {
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Id, "shop", Compose, null, EnvironmentId: environmentId), TestJson.Options, Ct));
    }

    private static Task<HttpResponseMessage> StartAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode) =>
        ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}", new StartDockerAppRunRequest(mode, ConfirmEnvironment: Prod),
            TestJson.Options, Ct);

    private static async Task NeedsAsync(HttpResponseMessage response, string permission) =>
        Assert.Contains(permission, (await ApiAssert.Error(response, HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired)).Message,
            StringComparison.Ordinal);

    [Fact]
    public async Task User_AppliesAndRefreshes_ButDoesNotUninstallOrReveal()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var user = ws.As((await TestMember.CreateAsync(api, ws, WorkspaceRoles.User)).Client);
        var app = await AppAsync(ws, null);

        await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(user, app.Id, DockerAppRunMode.Apply));
        await ApiAssert.Success<DockerAppResponse>(await user.Client.PostAsync($"{AppUrl(ws, app.Id)}/refresh", null, Ct));
        await NeedsAsync(await StartAsync(user, app.Id, DockerAppRunMode.Uninstall), Permissions.Apps.Edit);
        await NeedsAsync(await user.Client.DeleteAsync(AppUrl(ws, app.Id), Ct), Permissions.Apps.Edit);
    }

    [Fact]
    public async Task ProtectedEnvironment_UserOnlyPlans()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var user = ws.As((await TestMember.CreateAsync(api, ws, WorkspaceRoles.User)).Client);
        var prod = await CreateAsync(ws, Create(Prod, isProtected: true));
        var app = await AppAsync(ws, prod.Id);

        await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(user, app.Id, DockerAppRunMode.Plan));
        await NeedsAsync(await StartAsync(user, app.Id, DockerAppRunMode.Apply), Permissions.Apps.DeployProtected);
        foreach (var action in new[] { "start", "stop", "restart" })
            await NeedsAsync(await user.Client.PostAsync($"{AppUrl(ws, app.Id)}/{action}", null, Ct), Permissions.Apps.DeployProtected);
        var apply = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, app.Id, DockerAppRunMode.Apply));
        // Queued, running or done: the answer is the same, because the permission comes first.
        await NeedsAsync(await user.Client.PostAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{apply.Id}/cancel"), null, Ct), Permissions.Apps.DeployProtected);
    }

    [Fact]
    public async Task Editor_CannotLiftTheProtection_ByMovingTheApplicationOut()
    {
        await using var own = new DockerApiFactory();
        var ws = await TestWorkspace.CreateAsync(own);
        var editor = ws.As((await TestMember.CreateAsync(own, ws, WorkspaceRoles.User)).Client);
        await Grants.AddAsync(own, Permissions.Apps.Edit);
        var prod = await CreateAsync(ws, Create(Prod, isProtected: true));
        var app = await AppAsync(ws, prod.Id);

        await NeedsAsync(await editor.Client.PutAsJsonAsync(AppUrl(ws, app.Id), new UpdateDockerAppRequest(Compose, null), TestJson.Options, Ct),
            Permissions.Apps.DeployProtected);
        await ApiAssert.Success<DockerAppResponse>(await editor.Client.PutAsJsonAsync(AppUrl(ws, app.Id),
            new UpdateDockerAppRequest(Compose, null, EnvironmentId: prod.Id), TestJson.Options, Ct));
    }
}
