using System.Net;
using System.Reflection;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Extensions;
using TimeOps.Application.Common;
using TimeOps.Contracts.Systems;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SystemTest;

/// <summary><c>GET /api/v1/system</c>: facts about the running TimeOps process (docs/api/system.md).</summary>
public sealed class SystemTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Route = ApiRoutes.Prefix + SystemEndpoints.Group;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_SignedIn_ReturnsTheApiAssemblyVersion()
    {
        var client = await api.CreateSignedInClientAsync();

        var info = await ApiAssert.Success<SystemInfoResponse>(await client.GetAsync(Route, Ct));

        var expected = typeof(ApiRoutes).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.Equal(expected.Split('+')[0], info.Version.Number);
        Assert.DoesNotContain("+", info.Version.Number);
    }

    [Fact]
    public async Task Get_IsNeverKeptByTheBrowser()
    {
        var client = await api.CreateSignedInClientAsync();

        var response = await client.GetAsync(Route, Ct);

        // After an upgrade a reload must show the new version, never a stored answer.
        Assert.Equal(ApiResponseHeaders.NoStore, response.Headers.CacheControl?.ToString());
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Get_Anonymous_ReturnsUnauthorized() =>
        await ApiAssert.Error(await api.CreateClient().GetAsync(Route, Ct), HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);

    [Theory]
    [InlineData("0.1.0-dev.5+dbd632b464b3089ee9c58277667e55f3a3386978", "0.1.0-dev.5", "dbd632b464b3089ee9c58277667e55f3a3386978")]
    [InlineData("1.2.3", "1.2.3", null)]
    [InlineData("1.2.3+", "1.2.3", null)]
    public void Parse_SplitsVersionAndCommit(string informational, string number, string? commit)
    {
        var version = SystemInfo.ParseVersion(informational);

        Assert.Equal(number, version.Number);
        Assert.Equal(commit, version.Commit);
    }
}
