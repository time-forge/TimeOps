using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

public sealed class ServerBulkDeleteTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> DeleteManyAsync(TestWorkspace ws, params Guid[] ids) =>
        ws.Client.PostAsJsonAsync(ws.Url(ServerEndpoints.Group + ServerEndpoints.DeleteMany), new DeleteServersRequest(ids), Ct);

    private async Task<IReadOnlyList<ServerSummaryResponse>> ListAsync(TestWorkspace ws) =>
        (await ApiAssert.Success<PagedResponse<ServerSummaryResponse>>(await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group), Ct))).Items;

    [Fact]
    public async Task DeleteMany_RemovesOnlyTheGivenServers()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var one = await CreateAsync(ws, Create(NewHost()));
        var two = await CreateAsync(ws, Create(NewHost()));
        var kept = await CreateAsync(ws, Create(NewHost()));

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteManyAsync(ws, one.Id, two.Id, one.Id)).StatusCode);

        Assert.Equal([kept.Id], (await ListAsync(ws)).Select(s => s.Id));
    }

    [Fact]
    public async Task DeleteMany_PrivateCredentialSharedOnlyByDeletedServers_IsDeleted()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var first = await CreateAsync(ws, Create(NewHost()));
        var second = await CreateAsync(ws, Create(NewHost()));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
            var entity = (await repo.FindAsync(ws.Id, second.Id, Ct))!;
            entity.UpdateConnection(entity.Host, entity.Port, entity.Username, first.Credential.Id, DateTime.UtcNow);
            await repo.SaveChangesAsync(Ct);
        }

        await DeleteManyAsync(ws, first.Id, second.Id);

        await using var check = api.Services.CreateAsyncScope();
        Assert.Null(await check.ServiceProvider.GetRequiredService<ICredentialRepository>().FindAsync(ws.Id, first.Credential.Id, Ct));
    }

    [Fact]
    public async Task DeleteMany_UnknownId_DeletesNothing()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        await ApiAssert.Error(await DeleteManyAsync(ws, server.Id, Guid.CreateVersion7()), HttpStatusCode.NotFound, ServerErrors.Codes.NotFound);

        Assert.Single(await ListAsync(ws));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task DeleteMany_ServerOfAnotherWorkspace_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var foreign = await CreateAsync(other, Create(NewHost()));

        await ApiAssert.Error(await DeleteManyAsync(ws, foreign.Id), HttpStatusCode.NotFound, ServerErrors.Codes.NotFound);

        Assert.Single(await ListAsync(other));
    }

    [Fact]
    public async Task DeleteMany_NoIds_IsAValidationError()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await DeleteManyAsync(ws), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task DeleteMany_TooManyIds_IsAValidationError()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var ids = Enumerable.Range(0, DeleteServersRequest.MaxIds + 1).Select(_ => Guid.CreateVersion7()).ToArray();

        await ApiAssert.Error(await DeleteManyAsync(ws, ids), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }
}
