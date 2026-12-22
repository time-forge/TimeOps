using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

/// <summary>The servers list: name order, paged, filtered and searched by the Api.</summary>
public sealed class ServerListTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> GetAsync(TestWorkspace ws, string query = "") =>
        ws.Client.GetAsync(ws.Url(ServerEndpoints.Group) + query, Ct);

    private static async Task<PagedResponse<ServerSummaryResponse>> PageAsync(TestWorkspace ws, string query = "") =>
        await ApiAssert.Success<PagedResponse<ServerSummaryResponse>>(await GetAsync(ws, query));

    private async Task MarkUnreachableAsync(TestWorkspace ws, Guid serverId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
        (await repo.FindAsync(ws.Id, serverId, Ct))!.MarkUnreachable("test");
        await repo.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task List_PagesInNameOrder_WithTotal()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        foreach (var name in new[] { "c", "a", "e", "b", "d" }) await CreateAsync(ws, Create(NewHost(), name: name));

        var first = await PageAsync(ws, "?page=1&pageSize=2");
        var last = await PageAsync(ws, "?page=3&pageSize=2");

        Assert.Equal(5, first.Total);
        Assert.Equal(["a", "b"], first.Items.Select(s => s.Name));
        Assert.Equal(["e"], last.Items.Select(s => s.Name));
    }

    [Fact]
    public async Task List_SortsByTheGivenField()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        foreach (var name in new[] { "b", "c", "a" }) await CreateAsync(ws, Create(NewHost(), name: name));

        Assert.Equal(["c", "b", "a"], (await PageAsync(ws, "?sortBy=name&sortDesc=true")).Items.Select(s => s.Name));
        Assert.Equal(["a", "c", "b"], (await PageAsync(ws, "?sortBy=createdAt&sortDesc=true")).Items.Select(s => s.Name));
        Assert.Equal(["b", "c", "a"], (await PageAsync(ws, "?sortBy=createdAt")).Items.Select(s => s.Name));
    }

    [Fact]
    public async Task List_NoQuery_UsesDefaultPageSize()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var page = await PageAsync(ws);

        Assert.Equal(0, page.Total);
        Assert.Equal(1, page.Page);
        Assert.Equal(Paging.DefaultPageSize, page.PageSize);
    }

    [Fact]
    public async Task List_FiltersByStatusAndSearchesNameOrHost()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var web = await CreateAsync(ws, Create(NewHost("web"), name: "Web-01"));
        await CreateAsync(ws, Create(NewHost("dbhost"), name: "db-01"));
        await MarkUnreachableAsync(ws, web.Id);

        Assert.Equal(["Web-01"], (await PageAsync(ws, "?status=unreachable")).Items.Select(s => s.Name));
        Assert.Equal(["db-01"], (await PageAsync(ws, "?status=READY")).Items.Select(s => s.Name));
        Assert.Equal(["Web-01"], (await PageAsync(ws, "?search=WEB-0")).Items.Select(s => s.Name));
        // Host "dbhost.<guid>.test": "h", "o", "s", "t" are not hex digits, so no random guid in the other host matches.
        Assert.Equal(["db-01"], (await PageAsync(ws, "?search=dbhost.")).Items.Select(s => s.Name));
        Assert.Equal(0, (await PageAsync(ws, "?search=web&status=ready")).Total);
    }

    [Fact]
    public async Task List_OnlyThisWorkspace()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        await CreateAsync(other, Create(NewHost()));

        Assert.Equal(0, (await PageAsync(ws)).Total);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?page=100001")]
    [InlineData("?pageSize=101")]
    [InlineData("?status=gone")]
    [InlineData("?status=1")]
    public async Task List_InvalidQuery_IsAValidationError(string query)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await GetAsync(ws, query), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task List_TooLongSearch_IsAValidationError()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await GetAsync(ws, "?search=" + new string('x', Paging.SearchMaxLength + 1)),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task List_UnknownWorkspace_IsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        await ApiAssert.Error(await client.GetAsync($"{TestWorkspace.Route}/{Guid.CreateVersion7()}{ServerEndpoints.Group}", Ct),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
    }
}
