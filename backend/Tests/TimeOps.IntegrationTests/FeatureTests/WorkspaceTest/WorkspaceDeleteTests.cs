using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.CredentialTest;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using App = TimeOps.Domains.Entities.App;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;

namespace TimeOps.IntegrationTests.FeatureTests.WorkspaceTest;

/// <summary>
/// Deleting a workspace removes everything in it, on both providers. Postgres runs the workspace's cascades one after the
/// other and checks a RESTRICT key at once, so a child deleted later (a cluster node, a server, an application) must not
/// block a parent deleted earlier: inside a workspace every key cascades and the "cannot delete" rules are the services'.
/// </summary>
public sealed class WorkspaceDeleteTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CreateAppRequest Chart(Guid clusterId, string name) =>
        new(clusterId, name, "apps", AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", null, null, false, false, null);

    [Fact]
    public async Task Delete_WithCredentialServerClusterAndApplications_RemovesEverything()
    {
        var keep = await TestWorkspace.CreateAsync(api); // never the last workspace
        var ws = await TestWorkspace.CreateAsync(api);
        // A server using a saved credential, a k3s cluster on it, an imported cluster, an application on each.
        var server = await ServerRequests.CreateAsync(ws,
            ServerRequests.Create(ServerRequests.NewHost(FakeSshConnector.K3sPrefix), credentialName: "deploy-login"));
        var fromServer = await ApiAssert.Success<TimeOps.Contracts.Clusters.ClusterResponse>(
            await ClusterRequests.PostFromServerAsync(ws, server.Id));
        var imported = await ClusterRequests.ImportAsync(ws);
        // An environment with a rule on the cluster, named by a variable group scope, labelling an application.
        var prod = await EnvironmentTest.EnvironmentRequests.CreateAsync(ws, EnvironmentTest.EnvironmentRequests.Create("prod", false,
            new TimeOps.Contracts.Environments.EnvironmentRuleRequest(fromServer.Id, "*", TimeOps.Contracts.Environments.EnvironmentRuleMode.Default)));
        await ApiAssert.Success<TimeOps.Contracts.VariableGroups.VariableGroupResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url(TimeOps.Api.Endpoints.VariableGroupEndpoints.Group),
            new TimeOps.Contracts.VariableGroups.CreateVariableGroupRequest("prod-only", null,
                [new TimeOps.Contracts.VariableGroups.VariableGroupScopeRequest(fromServer.Id, "*", prod.Id)]), TestJson.Options, Ct));
        await AppTests.CreateAsync(ws, Chart(fromServer.Id, "in-prod") with { EnvironmentId = prod.Id });
        await AppTests.CreateAsync(ws, Chart(fromServer.Id, "on-server") with { EnvironmentId = prod.Id });
        await AppTests.CreateAsync(ws, Chart(imported.Id, "on-import"));
        // A library credential picked by a second server and by a Git repository (FKs from both tables).
        var shared = await CredentialRequests.CreateAsync(ws, CredentialRequests.UsernamePasswordRequest("shared-login"));
        await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(), auth: new SavedCredentialServerAuth(shared.Id)));
        var gitToken = await CredentialRequests.CreateAsync(ws, CredentialRequests.TokenRequest("git-token"));
        var repository = await ApiAssert.Success<TimeOps.Contracts.SourceRepositories.SourceRepositoryResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url(TimeOps.Api.Endpoints.SourceRepositoryEndpoints.Group),
            new TimeOps.Contracts.SourceRepositories.CreateSourceRepositoryRequest("charts", "https://github.com/org/charts", null, gitToken.Id),
            TestJson.Options, Ct));
        await AppTests.CreateAsync(ws, new CreateAppRequest(fromServer.Id, "from-git", "apps", AppSourceType.Git, null, null, null, null, null,
            false, false, null, Git: new AppGitSourceRequest(repository.Id, "apps/web", "main", null)));

        // An API token selecting this workspace (and the kept one): only its link row goes.
        var now = DateTime.UtcNow;
        ApiToken token;
        Guid dockerHostId;
        using (var setup = api.Services.CreateScope())
        {
            var owner = new User($"{Guid.NewGuid():N}@timeops.test", now);
            Assert.True((await setup.ServiceProvider.GetRequiredService<UserManager<User>>().CreateAsync(owner)).Succeeded);
            await ws.AddMemberAsync(api, owner.Id, WorkspaceRoles.User);
            token = new ApiToken(owner.Id, "delete test", new string('b', ApiToken.TokenHashLength - 12) + Guid.NewGuid().ToString("N")[..12],
                "tops_AbCdEfG", [ApiTokenScopes.McpRead], false, [ws.Id, keep.Id], now.AddDays(ApiToken.DefaultExpiryDays), "tester", now);
            var tokens = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IApiTokenRepository>();
            await tokens.AddAsync(token, Ct);
            await tokens.SaveChangesAsync(Ct);

            // A Docker host on the server, an application with a domain on it, a run with a log chunk (FKs from five tables).
            var dockerHost = new DockerHost(ws.Id, "docker", server.Id, "tester", now);
            var dockerHosts = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IDockerHostRepository>();
            await dockerHosts.AddAsync(dockerHost, Ct);
            await dockerHosts.SaveChangesAsync(Ct);
            var dockerApp = new DockerApp(ws.Id, dockerHost.Id, "shop", "dp1:ciphertext", DockerApp.DefaultTimeoutSeconds, "tester", now);
            dockerApp.SetEnvironment(prod.Id);
            dockerHostId = dockerHost.Id;
            dockerApp.AddDomain(Hostname.Parse("shop.example.com"), DockerAppDomain.RootPath, false, "web", 80, true, null, false, "tester", now);
            var dockerApps = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IDockerAppRepository>();
            await dockerApps.AddAsync(dockerApp, Ct);
            var dockerRun = new DockerAppRun(dockerApp, DockerAppRunMode.Plan, dockerApp.ComposeCiphertext, dockerApp.VariableGroupIdsJson(), null, dockerApp.ConfigVersion, "tester", now);
            Assert.True(await dockerApps.TryAddRunAsync(dockerRun, Ct));
            await dockerApps.AddRunLogAsync(new DockerAppRunLog(ws.Id, dockerRun.Id, null, 1, 1, "line", now), Ct);
            await dockerApps.SaveChangesAsync(Ct);
            // A build with a log chunk (build_runs, build_run_logs).
            var builds = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IBuildRunRepository>();
            var build = new BuildRun(ws.Id, new BuildRunInputs(BuildSourceKind.Path, BuildMethod.Dockerfile, null, null, null, "/srv/app", dockerHost.Id,
                "docker", BuildRun.DefaultDockerfile, BuildRun.RootContext, "app", null, false, BuildRun.DefaultTimeoutSeconds), "tester", now);
            Assert.True(await builds.TryAddAsync(build, Ct));
            await builds.AddLogAsync(new BuildRunLog(ws.Id, build.Id, null, 1, 1, "line", now), Ct);
            await builds.SaveChangesAsync(Ct);
            // A pipeline with a run and its step (three tables).
            var pipelines = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IPipelineRepository>();
            var pipeline = new Pipeline(ws.Id, "shop", "kind: Pipeline", "tester", now);
            await pipelines.AddAsync(pipeline, Ct);
            await pipelines.SaveChangesAsync(Ct);
            pipeline.TakeRunNumber();
            var pipelineRun = new PipelineRun(pipeline, "1", dockerHost.Id, "docker", "[]", "tester", now);
            Assert.True(await setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IPipelineRunRepository>()
                .TryAddAsync(pipelineRun, [new PipelineRunStep(pipelineRun, 1, "Build", "build")], Ct));
            var health = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IAppHealthRepository>();
            Assert.True(await health.TryAddAsync(new AppHealthRecord(ws.Id, AppHealthKind.DockerApplication, dockerApp.Id, now), Ct));
            var baseDomains = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IBaseDomainRepository>();
            await baseDomains.AddAsync(new BaseDomain(ws.Id, dockerHost.Id, Hostname.Parse("apps.example.com"), true, "tester", now), Ct);
            await baseDomains.SaveChangesAsync(Ct);
            var outbox = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IOutboxMessageRepository>();
            await outbox.AddAsync(new OutboxMessage(ws.Id, "test.workspace_delete", dockerHost.Id, now), Ct);
            await outbox.SaveChangesAsync(Ct);
            var settings = setup.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.ISettingRepository>();
            await settings.AddAsync(new Setting(ws.Id, "navigation", "{}", "tester", now), Ct);
            await settings.SaveChangesAsync(Ct);
        }

        // A rule on the Docker host too (composite FK from environment_rules to docker_hosts).
        await ApiAssert.Success<TimeOps.Contracts.Environments.EnvironmentResponse>(await ws.Client.PutAsJsonAsync(
            EnvironmentTest.EnvironmentRequests.Url(ws, $"/{prod.Id}"),
            new TimeOps.Contracts.Environments.UpdateEnvironmentRequest("prod", null, null, false,
            [
                new TimeOps.Contracts.Environments.EnvironmentRuleRequest(fromServer.Id, "*", TimeOps.Contracts.Environments.EnvironmentRuleMode.Default),
                new TimeOps.Contracts.Environments.EnvironmentRuleRequest(null, "*", TimeOps.Contracts.Environments.EnvironmentRuleMode.Only,
                    TimeOps.Contracts.Environments.EnvironmentRuleTarget.DockerHost, dockerHostId),
            ]), TestJson.Options, Ct));

        Assert.Equal(HttpStatusCode.NoContent, (await keep.Client.DeleteAsync($"/api/v1/workspaces/{ws.Id}", Ct)).StatusCode);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        Assert.False(await db.Set<Credential>().AnyAsync(c => c.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<Server>().AnyAsync(s => s.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<Cluster>().AnyAsync(c => c.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<ClusterNode>().AnyAsync(n => n.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<App>().AnyAsync(a => a.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<SourceRepository>().AnyAsync(r => r.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<AppEnvironment>().AnyAsync(e => e.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<EnvironmentRule>().AnyAsync(r => r.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<DockerHost>().AnyAsync(h => h.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<DockerApp>().AnyAsync(a => a.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<DockerAppVariableGroup>().AnyAsync(l => l.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<DockerAppDomain>().AnyAsync(d => d.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<DockerAppRun>().AnyAsync(r => r.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<DockerAppRunLog>().AnyAsync(l => l.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<BuildRun>().AnyAsync(r => r.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<BuildRunLog>().AnyAsync(l => l.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<Pipeline>().AnyAsync(p => p.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<PipelineRun>().AnyAsync(r => r.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<PipelineRunStep>().AnyAsync(s => s.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<AppHealthRecord>().AnyAsync(h => h.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<BaseDomain>().AnyAsync(b => b.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<OutboxMessage>().AnyAsync(m => m.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<Setting>().AnyAsync(f => f.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<WorkspaceMember>().AnyAsync(m => m.WorkspaceId == ws.Id, Ct));
        Assert.Equal([keep.Id], (await db.Set<ApiToken>().SingleAsync(t => t.Id == token.Id, Ct)).Workspaces.Select(w => w.WorkspaceId));
    }
}
