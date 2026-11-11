using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;
using RunEntity = TimeOps.Domains.Entities.ProvisionRun;
using RunEntityStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.RunTest;

/// <summary>The runs list: newest first, paged and filtered on the server (finished runs seeded directly).</summary>
public sealed class RunListTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    /// <summary>Snapshot of a seeded run (never executed: the run is already finished).</summary>
    private const string SeededYaml = "# seeded run";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Task<HttpResponseMessage> GetAsync(TestWorkspace ws, string query = "") =>
        ws.Client.GetAsync(ws.Url(RunEndpoints.Group) + query, Ct);

    private static async Task<PagedResponse<RunResponse>> PageAsync(TestWorkspace ws, string query = "") =>
        await ApiAssert.Success<PagedResponse<RunResponse>>(await GetAsync(ws, query));

    /// <summary>Finished runs (never picked up by the worker), the i-th queued i minutes after <see cref="Start"/>.</summary>
    private async Task SeedAsync(TestWorkspace ws, Guid serverId, params (string Profile, bool CheckMode, RunEntityStatus Status)[] runs)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var server = (await scope.ServiceProvider.GetRequiredService<IServerRepository>().FindAsync(ws.Id, serverId, Ct))!;
        var repo = scope.ServiceProvider.GetRequiredService<IRunRepository>();
        for (var i = 0; i < runs.Length; i++)
        {
            var at = Start.AddMinutes(i);
            var run = new RunEntity(ws.Id, server, runs[i].Profile, "h", runs[i].CheckMode, "{}", 1, "test", at, SeededYaml);
            run.Finish(runs[i].Status, null, at);
            await repo.AddAsync(run, Ct);
        }
        await repo.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task List_PagesNewestFirst_WithTotal()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        await SeedAsync(ws, server.Id, Enumerable.Range(0, 5).Select(i => ($"p{i}", false, RunEntityStatus.Succeeded)).ToArray());

        var first = await PageAsync(ws, "?page=1&pageSize=2");
        var last = await PageAsync(ws, "?page=3&pageSize=2");

        Assert.Equal(5, first.Total);
        Assert.Equal(1, first.Page);
        Assert.Equal(2, first.PageSize);
        Assert.Equal(["p4", "p3"], first.Items.Select(r => r.Profile));
        Assert.Equal(["p0"], last.Items.Select(r => r.Profile));
    }

    [Fact]
    public async Task List_SortsByTheGivenField()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        await SeedAsync(ws, server.Id,
            ("b", false, RunEntityStatus.Succeeded),
            ("c", false, RunEntityStatus.Failed),
            ("a", false, RunEntityStatus.Cancelled));

        Assert.Equal(["a", "b", "c"], (await PageAsync(ws, "?sortBy=profile")).Items.Select(r => r.Profile));
        Assert.Equal(["b", "c", "a"], (await PageAsync(ws, "?sortBy=queuedAt")).Items.Select(r => r.Profile));
        Assert.Equal(["b", "c", "a"], (await PageAsync(ws, "?sortBy=status&sortDesc=true")).Items.Select(r => r.Profile));
        Assert.Equal(3, (await PageAsync(ws, "?sortBy=serverName")).Total);
    }

    [Fact]
    public async Task List_NoQuery_UsesDefaultPageSize()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var page = await PageAsync(ws);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
        Assert.Equal(1, page.Page);
        Assert.Equal(RunListRequest.DefaultPageSize, page.PageSize);
    }

    [Fact]
    public async Task List_FiltersByStatusModeAndSearch()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost(), name: "edge-01"));
        await SeedAsync(ws, server.Id,
            ("k3s-server", false, RunEntityStatus.Failed),
            ("k3s-server", true, RunEntityStatus.Succeeded),
            ("base", false, RunEntityStatus.Succeeded));

        Assert.Equal(["k3s-server"], (await PageAsync(ws, "?status=failed")).Items.Select(r => r.Profile));
        Assert.Equal([true], (await PageAsync(ws, "?checkMode=true")).Items.Select(r => r.CheckMode));
        Assert.Equal(2, (await PageAsync(ws, "?search=K3S")).Total);
        Assert.Equal(3, (await PageAsync(ws, "?search=EDGE")).Total);
        Assert.Equal(1, (await PageAsync(ws, "?search=k3s&checkMode=false&status=failed")).Total);
    }

    [Fact]
    public async Task List_OnlyThisWorkspace()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(other, Create(NewHost()));
        await SeedAsync(other, server.Id, ("base", false, RunEntityStatus.Succeeded));

        Assert.Equal(0, (await PageAsync(ws)).Total);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=101")]
    [InlineData("?page=2000000000&pageSize=100")]
    [InlineData("?status=done")]
    [InlineData("?status=1")]
    public async Task List_OutOfRangePaging_IsAValidationError(string query)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await GetAsync(ws, query), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task List_TooLongSearch_IsAValidationError()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await GetAsync(ws, "?search=" + new string('x', RunListRequest.SearchMaxLength + 1)),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task List_UnknownWorkspace_IsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        await ApiAssert.Error(await client.GetAsync($"{TestWorkspace.Route}/{Guid.CreateVersion7()}{RunEndpoints.Group}", Ct),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
    }
}
