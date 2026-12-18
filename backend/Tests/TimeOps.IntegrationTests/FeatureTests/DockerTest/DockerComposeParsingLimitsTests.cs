using System.Net;
using System.Net.Http.Json;
using System.Text;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Contracts.Docker;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Kubernetes.Manifests;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>SEC-57: compose files are read through <see cref="YamlLimits"/> wherever they are parsed.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class DockerComposeParsingLimitsTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Service = "services:\n  web:\n    image: nginx\n    labels:\n";

    public static TheoryData<string> Hostile() => new() { DeepCompose(), BombCompose() };

    public static TheoryData<string> HostileToTheApi() => new()
    {
        DeepCompose(30_000),
        BombCompose(levels: 7),
        "services:\n  web:\n    image: nginx\n    environment: &a { X: \"${{ secrets.X }}\", y: *a }\n", // a cycle
    };

    [Theory]
    [MemberData(nameof(HostileToTheApi))]
    public async Task CreateApp_ComposeDeepOrAliasBomb_IsBadRequestOnCompose(string compose)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));

        var error = await ApiAssert.Error(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
                new CreateDockerAppRequest(host.Id, "web", compose, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Contains("compose", error.Details!.Keys);
    }

    [Theory]
    [MemberData(nameof(Hostile))]
    public void StartOrder_DeepOrAliasBomb_IsUnreadable(string compose) => Assert.Empty(ComposeOrder.StartOrder(compose));

    [Theory]
    [MemberData(nameof(Hostile))]
    public void ComposeServices_DeepOrAliasBomb_IsUnreadable(string compose) => Assert.Empty(DockerDomainMappings.ComposeServices(compose));

    [Theory]
    [MemberData(nameof(Hostile))]
    public void TemplateReferences_DeepOrAliasBomb_Throws(string compose) =>
        Assert.Throws<YamlLimitException>(() => DockerTemplateRenderer.References(compose));

    /// <summary>By default deeper than the limit, far from what would overflow the stack (that would stop the test host).</summary>
    internal static string Deep(int depth = YamlLimits.MaxDepth + 50) => new string('[', depth) + new string(']', depth);

    internal static string DeepCompose(int depth = YamlLimits.MaxDepth + 50) => Service + "      deep: x\n    x-deep: " + Deep(depth) + "\n";

    /// <summary>Levels of ten aliases each: five are a million nodes once expanded.</summary>
    internal static string BombCompose(int levels = 5)
    {
        var yaml = new StringBuilder("x-l0: &l0 [a,a,a,a,a,a,a,a,a,a]\n");
        for (var i = 1; i <= levels; i++) yaml.Append($"x-l{i}: &l{i} [{string.Join(",", Enumerable.Repeat($"*l{i - 1}", 10))}]\n");
        return yaml + Service + $"      bomb: x\n    x-bomb: *l{levels}\n";
    }
}
