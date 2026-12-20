using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Caching;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>Docker feature factory: SSH is the scripted <see cref="FakeSshConnector"/>, Docker scripts answered by <see cref="FakeDockerDaemon"/>.</summary>
public sealed class DockerApiFactory : TimeOpsApiFactory
{
    public DockerApiFactory()
    {
        var profiles = Ssh.ProfileRunner;
        Ssh.ProfileRunner = (host, script) => FakeDockerDaemon.IsDockerScript(script) ? Docker.Run(host, script) : profiles(host, script);
        DockerApi = new FakeDockerApi(Docker);
        Ssh.StreamOpener = (host, command) => command.Contains("docker system dial-stdio", StringComparison.Ordinal)
            ? DockerApi.Open(host)
            : throw new NotSupportedException(command);
    }

    public FakeDockerApi DockerApi { get; }

    public FakeSshConnector Ssh { get; } = new();

    public FakeDockerDaemon Docker { get; } = new();

    public FakeDnsResolver Dns { get; } = new();

    public FakeCertificateProbe Certificates { get; } = new();

    /// <summary>Records what the Api caches; the Api's own cache still answers.</summary>
    public RecordingCacheService Cache { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<ISshConnector>(Ssh));
        services.Replace(ServiceDescriptor.Singleton<TimeOps.Application.Abstractions.IDnsResolver>(Dns));
        services.Replace(ServiceDescriptor.Scoped<TimeOps.Application.Features.DomainNames.ICertificateProbe>(_ => Certificates));
        var cache = services.Single(d => d.ServiceType == typeof(ICacheService));
        services.Replace(ServiceDescriptor.Singleton<ICacheService>(sp =>
            Cache.Wrap((ICacheService)ActivatorUtilities.CreateInstance(sp, cache.ImplementationType!))));
    }
}
