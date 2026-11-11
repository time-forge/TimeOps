using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;
using RunEntity = TimeOps.Domains.Entities.ProvisionRun;
using RunEntityStatus = TimeOps.Domains.Entities.RunStatus;
using StepEntity = TimeOps.Domains.Entities.ProvisionRunStep;

namespace TimeOps.IntegrationTests.FeatureTests.RunTest;

/// <summary>Deleting runs (one or several): finished runs only; steps and logs go with them.</summary>
public sealed class RunDeleteTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    /// <summary>Snapshot of a seeded run (never executed: the run is already finished).</summary>
    private const string SeededYaml = "# seeded run";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string ById(TestWorkspace ws, Guid runId) => ws.Url($"{RunEndpoints.Group}/{runId}");

    private static Task<HttpResponseMessage> DeleteManyAsync(TestWorkspace ws, params Guid[] ids) =>
        ws.Client.PostAsJsonAsync(ws.Url(RunEndpoints.Group + RunEndpoints.DeleteMany), new DeleteRunsRequest(ids), Ct);

    private async Task<int> CountAsync(TestWorkspace ws) =>
        (await ApiAssert.Success<PagedResponse<RunResponse>>(await ws.Client.GetAsync(ws.Url(RunEndpoints.Group), Ct))).Total;

    /// <summary>Runs inserted directly (never picked up by the worker); a finished one gets a step.</summary>
    private async Task<Guid[]> SeedAsync(TestWorkspace ws, params RunEntityStatus[] statuses)
    {
        var server = await CreateAsync(ws, Create(NewHost()));
        await using var scope = api.Services.CreateAsyncScope();
        var entity = (await scope.ServiceProvider.GetRequiredService<IServerRepository>().FindAsync(ws.Id, server.Id, Ct))!;
        var repo = scope.ServiceProvider.GetRequiredService<IRunRepository>();
        var ids = new List<Guid>();
        foreach (var status in statuses)
        {
            var run = new RunEntity(ws.Id, entity, "base", "h", false, "{}", 1, "test", DateTime.UtcNow, SeededYaml);
            if (status is not (RunEntityStatus.Queued or RunEntityStatus.Running)) run.Finish(status, null, DateTime.UtcNow);
            await repo.AddAsync(run, Ct);
            if (status is not RunEntityStatus.Queued) await repo.AddStepAsync(new StepEntity(ws.Id, run.Id, 1, "s", "Step", DateTime.UtcNow), Ct);
            ids.Add(run.Id);
        }
        await repo.SaveChangesAsync(Ct);
        // "Running" = claimed by a live owner (lease in the future), as the worker does.
        for (var i = 0; i < statuses.Length; i++)
            if (statuses[i] == RunEntityStatus.Running)
                Assert.True(await repo.TryClaimAsync(ids[i], "test-owner", DateTime.UtcNow.AddHours(1), DateTime.UtcNow, Ct));
        return [.. ids];
    }

    [Fact]
    public async Task Delete_FinishedRun_RemovesItAndItsSteps()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var ids = await SeedAsync(ws, RunEntityStatus.Succeeded);

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ById(ws, ids[0]), Ct)).StatusCode);

        await ApiAssert.Error(await ws.Client.GetAsync(ById(ws, ids[0]), Ct), HttpStatusCode.NotFound, RunErrors.Codes.NotFound);
        await using var scope = api.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IRunRepository>().ListStepsAsync(ws.Id, ids[0], Ct));
    }

    [Fact]
    public async Task Delete_UnknownRun_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ws.Client.DeleteAsync(ById(ws, Guid.CreateVersion7()), Ct), HttpStatusCode.NotFound, RunErrors.Codes.NotFound);
    }

    [Theory]
    [InlineData(RunEntityStatus.Queued)]
    [InlineData(RunEntityStatus.Running)]
    public async Task Delete_ActiveRun_IsAConflict(RunEntityStatus status)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var ids = await SeedAsync(ws, status);

        await ApiAssert.Error(await ws.Client.DeleteAsync(ById(ws, ids[0]), Ct), HttpStatusCode.Conflict, RunErrors.Codes.Active);
    }

    [Fact]
    public async Task DeleteMany_RemovesOnlyTheGivenRuns()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var ids = await SeedAsync(ws, RunEntityStatus.Succeeded, RunEntityStatus.Failed, RunEntityStatus.Cancelled);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteManyAsync(ws, ids[0], ids[1], ids[0])).StatusCode);

        Assert.Equal(1, await CountAsync(ws));
    }

    [Fact]
    public async Task DeleteMany_WithAnActiveRun_DeletesNothing()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var ids = await SeedAsync(ws, RunEntityStatus.Succeeded, RunEntityStatus.Running);

        await ApiAssert.Error(await DeleteManyAsync(ws, ids), HttpStatusCode.Conflict, RunErrors.Codes.Active);

        Assert.Equal(2, await CountAsync(ws));
    }

    [Fact]
    public async Task DeleteMany_UnknownOrOtherWorkspaceRun_DeletesNothing()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var mine = await SeedAsync(ws, RunEntityStatus.Succeeded);
        var foreign = await SeedAsync(other, RunEntityStatus.Succeeded);

        await ApiAssert.Error(await DeleteManyAsync(ws, mine[0], foreign[0]), HttpStatusCode.NotFound, RunErrors.Codes.NotFound);

        Assert.Equal(1, await CountAsync(ws));
        Assert.Equal(1, await CountAsync(other));
    }

    [Fact]
    public async Task DeleteMany_NoIdsOrTooMany_IsAValidationError()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var tooMany = Enumerable.Range(0, DeleteRunsRequest.MaxIds + 1).Select(_ => Guid.CreateVersion7()).ToArray();

        await ApiAssert.Error(await DeleteManyAsync(ws), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await DeleteManyAsync(ws, tooMany), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }
}
