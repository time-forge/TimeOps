using System.Globalization;
using System.Text.Json;

namespace TimeOps.Docker;

/// <summary>
/// A container's details and the host's networks through the Docker API. The inspect body is read into records that
/// have no environment, command, entrypoint, arguments or health-check log: those values are never deserialized.
/// </summary>
public sealed partial class DockerApiSession
{
    private const string NetworksPath = "/networks";
    private const string InspectSuffix = "/json";
    private const char PortSeparator = '/';
    private const string InfoPath = "/info";
    /// <summary>Docker's refusal of a network with containers attached.</summary>
    private const string ActiveEndpoints = "active endpoints";
    private const string ExitedState = "exited";
    private const string DeadState = "dead";
    /// <summary>Docker's restart policy when none is set.</summary>
    private const string NoRestartPolicy = "no";

    /// <summary>The container's details; null when there is no such container.</summary>
    public async Task<ContainerDetails?> InspectContainerAsync(string container, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        var response = await _client.SendApiAsync(_connection, Get,
            $"{DockerApiConnection.ApiPrefix}{ContainersPath}/{Uri.EscapeDataString(container)}{InspectSuffix}", null, ct);
        if (response.Status == 404) return null;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ContainerInspect);
        var body = JsonSerializer.Deserialize<DetailBody>(response.Body, Json);
        if (body?.Id is not { Length: > 0 } id) throw DockerClient.ApiUnreadable(DockerClient.Operations.ContainerInspect);

        var ports = new List<PortInfo>();
        foreach (var (key, bindings) in body.NetworkSettings?.Ports ?? [])
        {
            var parts = key.Split(PortSeparator, 2);
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var containerPort)) continue;
            var protocol = parts.Length > 1 ? parts[1] : "";
            if (bindings is not { Count: > 0 }) ports.Add(new PortInfo("", null, containerPort, protocol));
            else
                foreach (var b in bindings)
                    ports.Add(new PortInfo(b.HostIp ?? "",
                        int.TryParse(b.HostPort, NumberStyles.None, CultureInfo.InvariantCulture, out var hostPort) && hostPort > 0 ? hostPort : null,
                        containerPort, protocol));
        }

        var state = body.State;
        return new ContainerDetails(
            id,
            (body.Name ?? container).TrimStart('/'),
            body.Config?.Image ?? "",
            body.Image ?? "",
            state?.Status ?? "",
            state?.Status is ExitedState or DeadState ? state.ExitCode : null,
            body.RestartCount ?? 0,
            ParseTime(body.Created),
            ParseTime(state?.StartedAt),
            ParseTime(state?.FinishedAt),
            body.HostConfig?.RestartPolicy?.Name is { Length: > 0 } policy ? policy : NoRestartPolicy,
            body.HostConfig?.RestartPolicy?.MaximumRetryCount ?? 0,
            state?.Health?.Status,
            state?.Health?.FailingStreak,
            body.HostConfig?.Memory is > 0 ? body.HostConfig.Memory : null,
            body.HostConfig?.NanoCpus is > 0 ? body.HostConfig.NanoCpus : null,
            [.. ports.OrderBy(p => p.ContainerPort).ThenBy(p => p.HostPort)],
            [.. (body.Mounts ?? []).Where(m => m.Destination is { Length: > 0 })
                .Select(m => new ContainerMount(m.Type ?? "", m.Name, m.Source, m.Destination!, m.RW == false))],
            [.. (body.NetworkSettings?.Networks ?? []).OrderBy(n => n.Key, StringComparer.Ordinal)
                .Select(n => new ContainerNetworkEndpoint(n.Key, NullIfEmpty(n.Value?.IPAddress),
                    [.. (n.Value?.Aliases ?? []).Distinct(StringComparer.Ordinal)]))],
            new SortedDictionary<string, string>(body.Config?.Labels ?? [], StringComparer.Ordinal));
    }

    /// <summary>Every network of the host with the containers attached to it (running or not), by name.</summary>
    public async Task<IReadOnlyList<HostNetwork>> ListNetworksAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}{NetworksPath}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.NetworkList);
        var networks = JsonSerializer.Deserialize<List<NetworkBody>>(response.Body, Json)
            ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.NetworkList);

        var listed = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}{ContainersPath}{ListAllQuery}", null, ct);
        DockerClient.EnsureApiOk(listed, DockerClient.Operations.ContainerList);
        var containers = JsonSerializer.Deserialize<List<NetworkedContainerBody>>(listed.Body, Json)
            ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.ContainerList);

        // A container lists its networks by name and id; both join (a network recreated under the same name, or renamed).
        var byNetworkId = new Dictionary<string, List<HostNetworkMember>>(StringComparer.Ordinal);
        var byNetworkName = new Dictionary<string, List<HostNetworkMember>>(StringComparer.Ordinal);
        foreach (var c in containers)
        {
            var name = (c.Names?.FirstOrDefault() ?? c.Id ?? "").TrimStart('/');
            if (name.Length == 0) continue;
            foreach (var (network, endpoint) in c.NetworkSettings?.Networks ?? [])
            {
                var member = new HostNetworkMember(name, NullIfEmpty(endpoint?.IPAddress));
                if (endpoint?.NetworkID is { Length: > 0 } networkId) Add(byNetworkId, networkId, member);
                else Add(byNetworkName, network, member);
            }
        }

        return [.. networks.Where(n => n.Name is { Length: > 0 })
            .Select(n =>
            {
                var attached = (n.Id is { } nid && byNetworkId.TryGetValue(nid, out var withId) ? withId : [])
                    .Concat(byNetworkName.TryGetValue(n.Name!, out var withName) ? withName : [])
                    .DistinctBy(m => m.Container)
                    .OrderBy(m => m.Container, StringComparer.Ordinal);
                return new HostNetwork(n.Id ?? "", n.Name!, n.Driver ?? "", n.Scope ?? "", n.Internal ?? false, ParseTime(n.Created),
                    [.. (n.IPAM?.Config ?? []).Select(c => c.Subnet).OfType<string>().Where(s => s.Length > 0)],
                    n.Labels ?? [], [.. attached]);
            })
            .OrderBy(n => n.Name, StringComparer.Ordinal)];
    }

    private static void Add(Dictionary<string, List<HostNetworkMember>> members, string key, HostNetworkMember member)
    {
        if (!members.TryGetValue(key, out var list)) members[key] = list = [];
        list.Add(member);
    }

    /// <summary>Removes a network by id; Docker refuses one with containers attached or a built-in one.</summary>
    public async Task<NetworkRemoval> RemoveNetworkAsync(string id, CancellationToken ct)
    {
        if (!NetworkRef.IsValid(id)) throw new ArgumentException("Not a network id.", nameof(id));
        var response = await _client.SendApiAsync(_connection, Delete, $"{DockerApiConnection.ApiPrefix}{NetworksPath}/{Uri.EscapeDataString(id)}", null, ct);
        if (response.Status == 404) return NetworkRemoval.NotFound;
        if (response.Status is 403 or 409 or 500 && response.Body.Contains(ActiveEndpoints, StringComparison.OrdinalIgnoreCase))
            return NetworkRemoval.InUse;
        if (response.Status == 403) return NetworkRemoval.Predefined;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.NetworkRemove);
        return NetworkRemoval.Removed;
    }

    /// <summary>The daemon's default address pools (<c>daemon.json</c> <c>default-address-pools</c>); empty = none configured.</summary>
    public async Task<IReadOnlyList<AddressPool>> AddressPoolsAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}{InfoPath}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.Info);
        var body = JsonSerializer.Deserialize<InfoBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.Info);
        return [.. (body.DefaultAddressPools ?? []).Where(p => p.Base is { Length: > 0 } && p.Size is > 0).Select(p => new AddressPool(p.Base!, p.Size!.Value))];
    }

    /// <summary>Docker's RFC 3339 times as UTC; its zero time (<c>0001-01-01</c>, never started) is null.</summary>
    private static DateTime? ParseTime(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
        && time.Year > 1 ? time : null;

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    // No Env, Cmd, Entrypoint, Args or Health.Log here, on purpose: they may hold secrets and are never read.
    private sealed record DetailBody(string? Id, string? Name, string? Image, string? Created, int? RestartCount, DetailState? State,
        DetailConfig? Config, DetailHostConfig? HostConfig, List<MountBody>? Mounts, DetailNetworkSettings? NetworkSettings);

    private sealed record DetailState(string? Status, int? ExitCode, string? StartedAt, string? FinishedAt, DetailHealth? Health);

    private sealed record DetailHealth(string? Status, int? FailingStreak);

    private sealed record DetailConfig(string? Image, Dictionary<string, string>? Labels);

    private sealed record DetailHostConfig(DetailRestartPolicy? RestartPolicy, long? Memory, long? NanoCpus);

    private sealed record DetailRestartPolicy(string? Name, int? MaximumRetryCount);

    private sealed record DetailNetworkSettings(Dictionary<string, List<PortBindingBody>?>? Ports, Dictionary<string, EndpointBody?>? Networks);

    private sealed record PortBindingBody(string? HostIp, string? HostPort);

    private sealed record EndpointBody(string? NetworkID, string? IPAddress, List<string>? Aliases);

    private sealed record NetworkBody(string? Id, string? Name, string? Driver, string? Scope, bool? Internal, string? Created, IpamBody? IPAM,
        Dictionary<string, string>? Labels);

    private sealed record IpamBody(List<IpamConfigBody>? Config);

    private sealed record IpamConfigBody(string? Subnet);

    private sealed record InfoBody(List<PoolBody>? DefaultAddressPools);

    private sealed record PoolBody(string? Base, int? Size);

    private sealed record NetworkedContainerBody(string? Id, List<string>? Names, NetworkedSettings? NetworkSettings);

    private sealed record NetworkedSettings(Dictionary<string, EndpointBody?>? Networks);
}
