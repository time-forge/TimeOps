using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Api;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.WorkspaceTest;

public sealed class WorkspaceTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>, IAsyncLifetime
{
    private const string Route = TestWorkspace.Route;
    private const string UnknownRoute = ApiRoutes.Prefix + "/does-not-exist";
    private const string JsonMediaType = "application/json";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() => _client = await api.CreateSignedInClientAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task List_OnStart_ContainsDefaultWorkspace()
    {
        var workspaces = await ApiAssert.Success<List<WorkspaceResponse>>(await _client.GetAsync(Route, Ct));

        Assert.Contains(workspaces, w => w.Slug == Workspace.DefaultSlug && w.Name == Workspace.DefaultName);
    }

    [Fact]
    public async Task Create_WithoutSlug_GeneratesSlugFromName()
    {
        var created = await ApiAssert.Success<WorkspaceResponse>(
            await _client.PostAsJsonAsync(Route, new CreateWorkspaceRequest("Không gian Đội Một", null, "team one"), Ct));

        Assert.Equal("khong-gian-doi-mot", created.Slug);
        Assert.Equal("team one", created.Description);
        Assert.Equal(DateTimeKind.Utc, created.CreatedAt.Kind);
        Assert.Null(created.UpdatedAt);
    }

    [Theory]
    [InlineData("42 Answers {v2}", "^workspace-42-answers-v2$")]
    [InlineData("Dots... & ~dashes~ --", "^dots-dashes$")]
    [InlineData("!!!", "^workspace(-[0-9]+)?$")]
    [InlineData("日本", "^workspace(-[0-9]+)?$")]
    public async Task Create_WithoutSlug_NameWithOtherCharacters_StillGetsAValidSlug(string name, string expected)
    {
        var created = await ApiAssert.Success<WorkspaceResponse>(await _client.PostAsJsonAsync(Route, new CreateWorkspaceRequest(name, null, null), Ct));

        Assert.Matches(expected, created.Slug);
        Assert.True(Workspace.IsValidSlug(created.Slug));
    }

    [Fact]
    public async Task Create_SameNameTwice_AddsNumericSuffix()
    {
        const string name = "Suffix Team";
        var first = await ApiAssert.Success<WorkspaceResponse>(await _client.PostAsJsonAsync(Route, new CreateWorkspaceRequest(name, null, null), Ct));
        var second = await ApiAssert.Success<WorkspaceResponse>(await _client.PostAsJsonAsync(Route, new CreateWorkspaceRequest(name, null, null), Ct));

        Assert.Equal("suffix-team", first.Slug);
        Assert.Equal("suffix-team-2", second.Slug);
    }

    [Fact]
    public async Task Create_WithTakenSlug_ReturnsConflict()
    {
        await ApiAssert.Error(
            await _client.PostAsJsonAsync(Route, new CreateWorkspaceRequest("Taken", Workspace.DefaultSlug, null), Ct),
            HttpStatusCode.Conflict, WorkspaceErrors.Codes.SlugTaken);
    }

    [Fact]
    public async Task Create_WithInvalidInput_ReturnsFieldErrors()
    {
        var error = await ApiAssert.Error(
            await _client.PostAsJsonAsync(Route, new CreateWorkspaceRequest("", "Bad Slug-", null), Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.NotNull(error.Details);
        Assert.Contains("name", error.Details.Keys);
        Assert.Contains("slug", error.Details.Keys);
    }

    [Fact]
    public async Task Get_Unknown_ReturnsNotFound()
    {
        await ApiAssert.Error(await _client.GetAsync($"{Route}/{Guid.NewGuid()}", Ct),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Update_ChangesNameSlugAndSetsUpdatedAt()
    {
        var ws = await TestWorkspace.CreateAsync(api, _client);
        var slug = $"renamed-{Guid.NewGuid():N}"[..20];

        var updated = await ApiAssert.Success<WorkspaceResponse>(
            await _client.PutAsJsonAsync(ws.Self, new UpdateWorkspaceRequest("Renamed", slug, null), Ct));

        Assert.Equal("Renamed", updated.Name);
        Assert.Equal(slug, updated.Slug);
        Assert.NotNull(updated.UpdatedAt);
    }

    [Fact]
    public async Task Update_ToAnotherWorkspacesSlug_ReturnsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api, _client);

        await ApiAssert.Error(
            await _client.PutAsJsonAsync(ws.Self, new UpdateWorkspaceRequest("Clash", Workspace.DefaultSlug, null), Ct),
            HttpStatusCode.Conflict, WorkspaceErrors.Codes.SlugTaken);
    }

    [Fact]
    public async Task Delete_Existing_ReturnsNoContent_ThenNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api, _client);

        var deleted = await _client.DeleteAsync(ws.Self, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        await ApiAssert.Error(await _client.GetAsync(ws.Self, Ct),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Delete_LastWorkspace_ReturnsConflict()
    {
        // Own database: this test needs to know it is deleting the only workspace.
        await using var isolated = new TimeOpsApiFactory();
        var client = await isolated.CreateSignedInClientAsync();
        var only = Assert.Single(await ApiAssert.Success<List<WorkspaceResponse>>(await client.GetAsync(Route, Ct)));

        await ApiAssert.Error(await client.DeleteAsync($"{Route}/{only.Id}", Ct),
            HttpStatusCode.Conflict, WorkspaceErrors.Codes.LastWorkspace);
    }

    /// <summary>Own database with a second workspace, so the last-workspace rule cannot answer first.</summary>
    private static async Task<(TimeOpsApiFactory Api, HttpClient Client, WorkspaceResponse Default)> WithDefaultAndAnotherAsync()
    {
        var isolated = new TimeOpsApiFactory();
        var client = await isolated.CreateSignedInClientAsync();
        await ApiAssert.Success<WorkspaceResponse>(await client.PostAsJsonAsync(Route, new CreateWorkspaceRequest("Other", null, null), Ct));
        var list = await ApiAssert.Success<List<WorkspaceResponse>>(await client.GetAsync(Route, Ct));
        return (isolated, client, Assert.Single(list, w => w.Slug == Workspace.DefaultSlug));
    }

    [Fact]
    public async Task Delete_DefaultWorkspace_ReturnsConflict_AndKeepsIt()
    {
        var (isolated, client, defaultWs) = await WithDefaultAndAnotherAsync();
        await using var _ = isolated;

        await ApiAssert.Error(await client.DeleteAsync($"{Route}/{defaultWs.Id}", Ct),
            HttpStatusCode.Conflict, WorkspaceErrors.Codes.DefaultWorkspace);

        await ApiAssert.Success<WorkspaceResponse>(await client.GetAsync($"{Route}/{defaultWs.Id}", Ct));
    }

    [Fact]
    public async Task Update_DefaultWorkspaceSlug_ReturnsConflict_AndKeepsIt()
    {
        var (isolated, client, defaultWs) = await WithDefaultAndAnotherAsync();
        await using var _ = isolated;

        await ApiAssert.Error(
            await client.PutAsJsonAsync($"{Route}/{defaultWs.Id}", new UpdateWorkspaceRequest("Default", "main", null), Ct),
            HttpStatusCode.Conflict, WorkspaceErrors.Codes.DefaultWorkspaceSlug);

        var after = await ApiAssert.Success<WorkspaceResponse>(await client.GetAsync($"{Route}/{defaultWs.Id}", Ct));
        Assert.Equal(Workspace.DefaultSlug, after.Slug);
    }

    [Fact]
    public async Task Update_DefaultWorkspaceNameAndDescription_KeepingItsSlug_Succeeds()
    {
        var (isolated, client, defaultWs) = await WithDefaultAndAnotherAsync();
        await using var _ = isolated;

        // The slug as typed: case and spaces are normalized before the comparison, as when it is saved.
        var updated = await ApiAssert.Success<WorkspaceResponse>(await client.PutAsJsonAsync(
            $"{Route}/{defaultWs.Id}", new UpdateWorkspaceRequest("Main team", " Default ", "Everything"), Ct));

        Assert.Equal("Main team", updated.Name);
        Assert.Equal(Workspace.DefaultSlug, updated.Slug);
        Assert.Equal("Everything", updated.Description);
    }

    [Fact]
    public async Task Post_MalformedJson_ReturnsBadRequestEnvelope()
    {
        using var content = new StringContent("{\"name\": ", Encoding.UTF8, JsonMediaType);

        await ApiAssert.Error(await _client.PostAsync(Route, content, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.BadRequest);
    }

    [Fact]
    public async Task UnknownRoute_ReturnsNotFoundEnvelope()
    {
        await ApiAssert.Error(await _client.GetAsync(UnknownRoute, Ct),
            HttpStatusCode.NotFound, CommonErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Create_WithReplacedSlugService_UsesTheFake()
    {
        // How tests swap a port for a fake (external systems: SSH, Kubernetes, registries) without touching the Api.
        await using var withFake = TimeOpsApiFactory.WithServices(services =>
            services.Replace(ServiceDescriptor.Scoped<IWorkspaceSlugService, FixedPrefixSlugService>()));
        var client = await withFake.CreateSignedInClientAsync();

        var created = await ApiAssert.Success<WorkspaceResponse>(
            await client.PostAsJsonAsync(Route, new CreateWorkspaceRequest("Any name", null, null), Ct));

        Assert.StartsWith(FixedPrefixSlugService.Prefix, created.Slug, StringComparison.Ordinal);
    }
}
