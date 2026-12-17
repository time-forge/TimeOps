using System.Net;
using TimeOps.Application.Common;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class AnonymousAccessTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string OpenApiDocument = "/openapi/v1.json";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Workspaces_Anonymous_ReturnsUnauthorized() =>
        await ApiAssert.Error(
            await api.CreateClient().GetAsync(TestWorkspace.Route, Ct), HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);

    [Fact]
    public async Task Me_Anonymous_ReturnsUnauthorized() =>
        await ApiAssert.Error(
            await api.CreateClient().GetAsync(AuthRoutes.Me, Ct), HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);

    [Fact]
    public async Task OpenApi_Anonymous_IsReachable() =>
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().GetAsync(OpenApiDocument, Ct)).StatusCode);
}
