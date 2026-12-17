using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using System.Net.Http.Json;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;
using ServerStatus = TimeOps.Contracts.Servers.ServerStatus;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

/// <summary>The monitoring worker is off in tests; these call the service it runs, one sample at a time.</summary>
public sealed class MonitoringTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task SampleAsync(TestWorkspace ws, Guid serverId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IServerMonitoringService>().SampleAsync(ws.Id, serverId, Ct);
    }

    private async Task<ServerDetailResponse> GetAsync(TestWorkspace ws, Guid serverId) =>
        await ApiAssert.Success<ServerDetailResponse>(await ws.Client.GetAsync(ById(ws, serverId), Ct));

    [Fact]
    public async Task Sample_Ok_AddsHistoryAndUpdatesLatest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        await SampleAsync(ws, server.Id);

        var detail = await GetAsync(ws, server.Id);
        Assert.Equal(ServerStatus.Ready, detail.Status);
        Assert.Equal(2, detail.MetricsHistory.Count);
        Assert.True(detail.MetricsHistory[0].SampledAt <= detail.MetricsHistory[1].SampledAt);
        Assert.Equal(detail.MetricsHistory[1].SampledAt, detail.Metrics!.SampledAt);
        Assert.Equal(2, detail.Metrics.Filesystems.Count);
        var list = await ApiAssert.Success<PagedResponse<ServerSummaryResponse>>(await ws.Client.GetAsync(ws.Url(TimeOps.Api.Endpoints.ServerEndpoints.Group), Ct));
        Assert.Equal(2, Assert.Single(list.Items).Metrics!.Filesystems.Count);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Sample_HostKeyChanged_WarnsAndRecordsNothing()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var rotated = api.Ssh.RotateHostKey(host);

        await SampleAsync(ws, server.Id);

        var detail = await GetAsync(ws, server.Id);
        Assert.Equal(ServerStatus.Warning, detail.Status);
        Assert.Contains(rotated, detail.StatusReason, StringComparison.Ordinal);
        Assert.Single(detail.MetricsHistory);
        Assert.Equal(server.HostKey.Fingerprint, detail.HostKey.Fingerprint);
    }

    [Fact]
    public async Task Sample_UnreadableMetrics_IsWarningWithReason()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        api.Ssh.BreakMetricsOnce(host);

        await SampleAsync(ws, server.Id);

        var detail = await GetAsync(ws, server.Id);
        Assert.Equal(ServerStatus.Warning, detail.Status);
        Assert.Contains("Metrics could not be read", detail.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sample_Unreachable_MarksServerWithReason()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            // Point the saved server at an unreachable address without going through the API (which would test it).
            var repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
            var entity = (await repo.FindAsync(ws.Id, server.Id, Ct))!;
            entity.UpdateConnection(NewHost("unreachable"), 22, Username, entity.CredentialId, DateTime.UtcNow);
            await repo.SaveChangesAsync(Ct);
        }

        await SampleAsync(ws, server.Id);

        var detail = await GetAsync(ws, server.Id);
        Assert.Equal(ServerStatus.Unreachable, detail.Status);
        Assert.Contains("could not be reached", detail.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sample_UnexpectedErrorDuringScript_MarksUnreachable()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        api.Ssh.FailNextRun(host, new InvalidOperationException("library failure"));

        await SampleAsync(ws, server.Id);

        var detail = await GetAsync(ws, server.Id);
        Assert.Equal(ServerStatus.Unreachable, detail.Status);
        Assert.DoesNotContain("library failure", detail.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sample_ServerMovedWhileSampling_DoesNotOverwriteTheUserChange()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var oldHost = NewHost();
        var newHost = NewHost();
        var server = await CreateAsync(ws, Create(oldHost));
        api.Ssh.DuringNextRun(oldHost, async () =>
        {
            var moved = await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
                new UpdateServerRequest(server.Name, newHost, 22, Username, new PasswordServerAuth(Password), FakeSshConnector.FingerprintOf(newHost)),
                TestJson.Options, Ct);
            Assert.Equal(System.Net.HttpStatusCode.OK, moved.StatusCode);
        });

        await SampleAsync(ws, server.Id);

        var detail = await GetAsync(ws, server.Id);
        Assert.Equal(newHost, detail.Host);
        Assert.Equal(FakeSshConnector.FingerprintOf(newHost), detail.HostKey.Fingerprint);
        Assert.Equal(2, detail.MetricsHistory.Count); // create + update; the stale sample of the old host is dropped
    }

    [Fact]
    public async Task Sample_ServerDeletedWhileSampling_IsSkipped()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        api.Ssh.DuringNextRun(host, async () => await ws.Client.DeleteAsync(ById(ws, server.Id), Ct));

        await SampleAsync(ws, server.Id); // must not throw

        await ApiAssert.Error(await ws.Client.GetAsync(ById(ws, server.Id), Ct), System.Net.HttpStatusCode.NotFound, ServerErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Sample_DeletedServer_DoesNothing()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await SampleAsync(ws, Guid.CreateVersion7());
    }

    [Fact]
    public async Task Prune_DeletesSamplesOlderThanRetention()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        var metrics = new ServerMetrics(1, 0, 0, 0, 1, 2, 1, 2, 10, null);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
            await repo.AddSampleAsync(new ServerMetricSample(ws.Id, server.Id, metrics, DateTime.UtcNow.AddDays(-1)), Ct);
            await repo.SaveChangesAsync(Ct);
        }

        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IServerMonitoringService>().PruneAsync(Ct) >= 1);
            var since = DateTime.UtcNow.AddDays(-2);
            var left = await scope.ServiceProvider.GetRequiredService<IServerRepository>().ListSamplesAsync(ws.Id, server.Id, since, Ct);
            Assert.Single(left); // the sample taken on create
        }
    }
}
