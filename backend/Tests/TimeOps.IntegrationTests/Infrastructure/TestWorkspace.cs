using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>
/// A workspace owned by one test (Commerce's "own tenant per test"): tests that share a factory and a database stay
/// independent because every call they make is scoped to their own workspace. Feature tests start with
/// <c>var ws = await TestWorkspace.CreateAsync(api);</c> and never use the Default workspace or another test's data.
/// </summary>
public sealed class TestWorkspace
{
    public const string Route = ApiRoutes.Prefix + WorkspaceEndpoints.Group;
    private const string NamePrefix = "test";

    private TestWorkspace(WorkspaceResponse workspace, HttpClient client)
    {
        Workspace = workspace;
        Client = client;
    }

    public WorkspaceResponse Workspace { get; }

    public Guid Id => Workspace.Id;

    /// <summary>Client of this test, signed in as the factory's system admin unless another client was passed.</summary>
    public HttpClient Client { get; }

    /// <summary>This workspace's own route: <c>/api/v1/workspaces/{id}</c>.</summary>
    public string Self => $"{Route}/{Id}";

    /// <summary>A workspace-scoped route: <c>Url(ServerEndpoints.Group)</c> → <c>/api/v1/workspaces/{id}/servers</c>.</summary>
    public string Url(string relative) => $"{Self}/{relative.TrimStart('/')}";

    /// <summary>The same workspace, called by another user.</summary>
    public TestWorkspace As(HttpClient client) => new(Workspace, client);

    /// <summary>Makes a user a member of this workspace with a system role (<see cref="WorkspaceRoles"/>).</summary>
    public Task<WorkspaceMember> AddMemberAsync(TimeOpsApiFactory api, Guid userId, string role) =>
        AddMemberAsync(api, userId, WorkspaceRoles.IdOf(role));

    public async Task<WorkspaceMember> AddMemberAsync(TimeOpsApiFactory api, Guid userId, Guid roleId)
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        using var scope = api.Services.CreateScope();
        var members = scope.ServiceProvider.GetRequiredService<IWorkspaceMemberRepository>();
        var member = new WorkspaceMember(Id, userId, roleId, "tester", DateTime.UtcNow);
        await members.AddAsync(member, ct);
        await members.SaveChangesAsync(ct);
        return member;
    }

    public static async Task<TestWorkspace> CreateAsync(TimeOpsApiFactory api, HttpClient? client = null)
    {
        client ??= await api.CreateSignedInClientAsync();
        var name = $"{NamePrefix} {Guid.NewGuid():N}";
        var response = await client.PostAsJsonAsync(
            Route, new CreateWorkspaceRequest(name, Slug: null, Description: null), Xunit.TestContext.Current.CancellationToken);
        return new TestWorkspace(await ApiAssert.Success<WorkspaceResponse>(response), client);
    }
}
