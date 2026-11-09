using TimeOps.Infra.Extensions;

namespace TimeOps.Api.Workers;

/// <summary>
/// Migrates the database and seeds the default workspace when the host starts, before Kestrel accepts requests
/// and before Data Protection reads its key ring (registered first in Program.cs).
/// </summary>
public sealed class DatabaseInitializer(IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => services.InitializeTimeOpsDatabaseAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
