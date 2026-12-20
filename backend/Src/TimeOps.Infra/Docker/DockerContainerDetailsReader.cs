using Microsoft.Extensions.Logging;
using TimeOps.Docker;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Docker;

/// <summary>
/// The inspect details of a project's containers, after its <c>compose ps</c> (spec 2026-12-20-docker-app-resource-view-design,
/// decision 3): one Docker API session on the same SSH session, one inspect after the other. Best effort: a container gone
/// meanwhile (404) is left out, and a failure returns what was read so far; the caller's own work never fails because of it.
/// </summary>
internal static class DockerContainerDetailsReader
{
    /// <summary>
    /// The whole read's limit: Docker API calls have no timeout of their own, and a hung reply must not hold a run's last
    /// step (and its host) or a Refresh.
    /// </summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    public static async Task<IReadOnlyDictionary<string, ContainerDetails>> ReadAsync(DockerClient client, IReadOnlyList<ContainerInfo> containers,
        ILogger logger, CancellationToken ct)
    {
        var details = new Dictionary<string, ContainerDetails>(StringComparer.Ordinal);
        if (containers.Count == 0) return details;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ReadTimeout);
        try
        {
            await using var api = await client.OpenApiSessionAsync(limit.Token);
            foreach (var container in containers)
            {
                if (!ContainerRef.IsValid(container.Name)) continue;
                if (await api.InspectContainerAsync(container.Name, limit.Token) is { } inspected) details[container.Name] = inspected;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Reading container details timed out after {Count} of {Total}", details.Count, containers.Count);
        }
        // A dropped or refused SSH channel leaves the relay as SshConnectException (OpenStreamAsync does not map it).
        catch (Exception error) when (error is DockerCommandException or IOException or TimeoutException or SshConnectException)
        {
            logger.LogWarning("Reading container details failed after {Count} of {Total}: {Error}", details.Count, containers.Count, error.Message);
        }
        return details;
    }
}
