using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;

/// <summary>Every workspace endpoint of the running Api, found in its route table: a new one is covered without a new test.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed partial class EndpointAccessTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Route(string Name, string Method, string Url, RouteEndpoint Endpoint)
    {
        public bool Reads => Method == HttpMethod.Get.Method;
        public IReadOnlyList<string> Permissions => Endpoint.Metadata.OfType<PermissionAttribute>().Select(p => p.Permission).ToList();
    }

    [GeneratedRegex(@"\{(?<name>[^}:?]+)(?<guid>:guid)?[^}]*\}")]
    private static partial Regex Parameter();

    private List<Route> Routes(Guid workspaceId)
    {
        var routes = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.GetParameter(WorkspaceAuthorization.WorkspaceParameter) is not null)
            .Select(e => new Route(e.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName,
                e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single(),
                Parameter().Replace(e.RoutePattern.RawText!, m => m.Groups["name"].Value == WorkspaceAuthorization.WorkspaceParameter ? workspaceId.ToString()
                    : m.Groups["guid"].Success ? Guid.NewGuid().ToString() : "x"), e))
            .ToList();
        Assert.True(routes.Count > 150, $"Only {routes.Count} workspace endpoints found.");
        return routes;
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, Route route) =>
        client.SendAsync(new HttpRequestMessage(new HttpMethod(route.Method), route.Url), Ct);

    [Fact]
    public async Task Outsider_GetsNotFound_FromEveryEndpoint()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var outsider = await TestMember.CreateAsync(api, other, WorkspaceRoles.Admin); // an admin, elsewhere

        foreach (var route in Routes(ws.Id))
        {
            var response = await SendAsync(outsider.Client, route);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{route.Name}: {response.StatusCode}");
            await ApiAssert.Error(response, HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
        }
    }

    [Fact]
    public async Task Anonymous_GetsUnauthorized_FromEveryEndpoint()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var client = api.CreateClient();

        foreach (var route in Routes(ws.Id))
            Assert.True((await SendAsync(client, route)).StatusCode == HttpStatusCode.Unauthorized, route.Name);
    }

    [Fact]
    public async Task MemberWithoutPermissions_IsForbidden_WhereOneIsDeclared()
    {
        await using var own = new TimeOpsApiFactory(); // grants are installation-wide
        var ws = await TestWorkspace.CreateAsync(own);
        var member = await TestMember.CreateAsync(own, ws, WorkspaceRoles.User);
        using (var scope = own.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<RolePermission>().ExecuteDeleteAsync(Ct);

        foreach (var route in Routes(ws.Id).Where(r => r.Permissions.Count > 0))
        {
            var response = await SendAsync(member.Client, route);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{route.Name}: {response.StatusCode}");
            var error = await ApiAssert.Error(response, HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
            Assert.Contains(route.Permissions, p => error.Message.Contains(p, StringComparison.Ordinal));
        }
        await ApiAssert.Success<object>(await member.Client.GetAsync(ws.Url(ServerEndpoints.Group), Ct));
    }

    /// <summary>The exceptions to "a read is for members, a write needs a permission". Adding one is a decision: change this list with it.</summary>
    [Fact]
    public void Exceptions_AreTheAgreedOnes()
    {
        var routes = Routes(Guid.NewGuid());
        bool IsSystemAdmin(Route r) => r.Endpoint.Metadata.OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any(a => a.Policy == Policies.SystemAdmin);

        Assert.Equal(new[]
            {
                ClusterResourceEndpoints.Operations.RevealSecret,
                ServerFileEndpoints.Operations.List, ServerFileEndpoints.Operations.CheckDownload, ServerFileEndpoints.Operations.Download,
            }.Order(),
            routes.Where(r => r.Reads && r.Permissions.Count > 0).Select(r => r.Name).Order());
        Assert.Equal([DockerAppEndpoints.Operations.Refresh],
            routes.Where(r => !r.Reads && r.Permissions.Count == 0 && !IsSystemAdmin(r)).Select(r => r.Name));
        Assert.Equal(new[]
            {
                WorkspaceEndpoints.Operations.Delete, InstanceDomainEndpoints.Operations.Get, InstanceDomainEndpoints.Operations.Set,
                InstanceDomainEndpoints.Operations.Delete,
            }.Order(),
            routes.Where(IsSystemAdmin).Select(r => r.Name).Order());
        Assert.All(routes.SelectMany(r => r.Permissions), p => Assert.True(Permissions.IsKnown(p), p));
    }

    [Fact]
    public async Task CreatingAndDeletingWorkspaces_IsForSystemAdmins()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var admin = await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin);

        await ApiAssert.Error(await SendAsync(admin.Client, new Route("", HttpMethod.Post.Method, TestWorkspace.Route, null!)),
            HttpStatusCode.Forbidden, CommonErrors.Codes.Forbidden);
        await ApiAssert.Error(await admin.Client.DeleteAsync(ws.Self, Ct), HttpStatusCode.Forbidden, CommonErrors.Codes.Forbidden);
    }

    private static async Task<InvalidOperationException> StartFailsAsync(Action<RouteGroupBuilder> map)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddHostedService<EndpointAccessCheck>();
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        map(app.MapGroup(ApiRoutes.Prefix).RequireWorkspaceAccess());
        return await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync(Ct));
    }

    [Fact]
    public async Task UndeclaredWrite_StopsTheStart() =>
        Assert.Contains("declares no access", (await StartFailsAsync(g =>
            g.MapGroup("/workspaces/{workspaceId:guid}").MapPost("/things", () => Results.Ok()))).Message, StringComparison.Ordinal);

    [Fact]
    public async Task PermissionWithoutAWorkspace_StopsTheStart() =>
        Assert.Contains("requires a permission", (await StartFailsAsync(g =>
            g.MapPost("/things", () => Results.Ok()).RequirePermission(Permissions.Apps.Edit))).Message, StringComparison.Ordinal);
}
