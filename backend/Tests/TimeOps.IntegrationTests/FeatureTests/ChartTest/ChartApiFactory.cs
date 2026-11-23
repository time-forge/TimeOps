using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Kubernetes.Charts;

namespace TimeOps.IntegrationTests.FeatureTests.ChartTest;

/// <summary>The Api with chart repositories served by <see cref="FakeChartRepositoryReader"/> (no HTTP).</summary>
public sealed class ChartApiFactory : TimeOpsApiFactory
{
    public FakeChartRepositoryReader Charts { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton<IChartRepositoryReader>(Charts));
}
