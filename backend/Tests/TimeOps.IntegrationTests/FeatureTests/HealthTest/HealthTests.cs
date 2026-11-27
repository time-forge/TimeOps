using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Api;
using TimeOps.Application.Abstractions;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.HealthTest;

/// <summary>Probes: <c>/healthz</c> (liveness, no dependency) and <c>/readyz</c> (database reachable), anonymous.</summary>
public sealed class HealthTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Healthy = "Healthy";
    private const string Unhealthy = "Unhealthy";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ApiRoutes.Liveness)]
    [InlineData(ApiRoutes.Readiness)]
    public async Task Probe_Anonymous_IsHealthy_NotTheUi(string path)
    {
        var response = await api.CreateClient().GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Healthy, await response.Content.ReadAsStringAsync(Ct)); // not index.html, no details
    }

    [Fact]
    public async Task Readiness_DatabaseDown_Is503_LivenessStillHealthy()
    {
        await using var down = TimeOpsApiFactory.WithServices(s => s.Replace(ServiceDescriptor.Scoped<IDatabaseHealth, DownDatabase>()));
        var client = down.CreateClient();

        var ready = await client.GetAsync(ApiRoutes.Readiness, Ct);
        var live = await client.GetAsync(ApiRoutes.Liveness, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(Unhealthy, await ready.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    private sealed class DownDatabase : IDatabaseHealth
    {
        public Task<bool> CanConnectAsync(CancellationToken ct) => Task.FromResult(false);
    }
}
