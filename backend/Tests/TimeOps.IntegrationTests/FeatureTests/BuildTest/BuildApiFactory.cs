using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Application.Features.Builds;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;

namespace TimeOps.IntegrationTests.FeatureTests.BuildTest;

/// <summary>
/// Builds factory: hosts are <see cref="FakeBuildHosts"/>; sources are the real adapter (file:// repositories, and
/// <see cref="PathRoot"/> as the one allowed build root).
/// </summary>
public sealed class BuildApiFactory : TimeOpsApiFactory
{
    private const string PathRootsKey = BuildsOptions.Section + ":PathRoots:0";

    public FakeBuildHosts Hosts { get; } = new();

    /// <summary>The allowed root of path builds (deleted on dispose).</summary>
    public string PathRoot { get; } = Directory.CreateTempSubdirectory("timeops-build-root").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting(PathRootsKey, PathRoot);
    }

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton<IBuildHosts>(Hosts));

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(PathRoot)) Directory.Delete(PathRoot, recursive: true);
    }
}
