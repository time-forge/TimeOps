using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Provisioning.Profiles;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Provisioning;

public static class ProvisioningSetup
{
    /// <summary>Engine services every host needs: the SSH connector (stateless, singleton).</summary>
    public static IServiceCollection AddTimeOpsProvisioning(this IServiceCollection services)
    {
        services.TryAddSingleton<ISshConnector, SshNetConnector>();
        // Built-ins parse once; a broken embedded profile fails when the host first resolves the catalog (startup).
        services.TryAddSingleton(_ => ProfileCatalog.LoadBuiltIns());
        return services;
    }
}
