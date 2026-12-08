using TimeOps.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// The host's shared network (<see cref="DockerNetworks.Shared"/>, spec 2026-12-08-docker-shared-network-design): ensured
/// by host Check and by every plan / apply run, joined by template databases. The one place that calls the engine for it.
/// </summary>
internal static class DockerSharedNetwork
{
    public const string CreatedFormat = "Created {0}";
    public const string JoinedFormat = "{0} joined {1} as {2}";

    /// <summary>
    /// Makes sure the network exists: an existing one is left as it is and nothing is logged; a missing one is created and
    /// <paramref name="line"/> gets <see cref="CreatedFormat"/>.
    /// </summary>
    public static async Task EnsureAsync(DockerClient client, Action<string>? line, CancellationToken ct)
    {
        await using var api = await client.OpenApiSessionAsync(ct);
        var ensured = await api.EnsureNetworkAsync(DockerNetworks.Shared, ct);
        if (ensured.Created) line?.Invoke(string.Format(System.Globalization.CultureInfo.InvariantCulture, CreatedFormat, DockerNetworks.Shared));
    }

    /// <summary>
    /// Attaches every container of <paramref name="service"/> in <paramref name="containers"/> to the network under the alias
    /// <paramref name="alias"/> (the application's name), one <see cref="JoinedFormat"/> line each. Returns false when the
    /// service has no container.
    /// </summary>
    public static async Task<bool> JoinAsync(DockerClient client, IReadOnlyList<ContainerInfo> containers, string service, string alias,
        Action<string> line, CancellationToken ct)
    {
        var targets = containers.Where(c => c.Service == service && c.Name.Length > 0).ToList();
        if (targets.Count == 0) return false;
        await using var api = await client.OpenApiSessionAsync(ct);
        foreach (var container in targets)
        {
            await api.ConnectNetworkAsync(DockerNetworks.Shared, container.Name, ct, [alias]);
            line(string.Format(System.Globalization.CultureInfo.InvariantCulture, JoinedFormat, container.Name, DockerNetworks.Shared, alias));
        }
        return true;
    }
}
