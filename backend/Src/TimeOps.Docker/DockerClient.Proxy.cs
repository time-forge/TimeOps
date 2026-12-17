using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TimeOps.Docker;

/// <summary>The host's public addresses; null = none found.</summary>
public sealed record HostAddresses(string? Ipv4, string? Ipv6);

/// <summary>A host port in use: by a container (<c>container &lt;name&gt;</c>) or a process (<c>process &lt;name&gt;</c>).</summary>
public sealed record PortUser(int Port, string Owner);

/// <summary>
/// What the Docker API says about a container's networking. <see cref="NetworkMode"/> is <c>host</c> for
/// <c>network_mode: host</c>; <see cref="Networks"/> are the user networks it is attached to (names).
/// </summary>
public sealed record ContainerNetworks(string Id, string Name, bool Running, string NetworkMode, IReadOnlyList<string> Networks);

/// <summary>
/// Host-level operations a reverse proxy needs (spec 2026-12-05-docker-domains-design): public addresses, port owners,
/// files in a project's <c>dynamic/</c> directory, and container networks through the Docker API. Knows nothing about
/// domains.
/// </summary>
public sealed partial class DockerClient
{
    public const string ProxyFileDirectory = "dynamic";
    private const string ContainerPrefix = "container ";

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,99}\\.yaml\\z")]
    private static partial Regex ProxyFileName();

    public static bool IsValidProxyFile(string? name) => name is not null && ProxyFileName().IsMatch(name) && !name.Contains("..", StringComparison.Ordinal);

    public static class ProxyOperations
    {
        public const string PublicAddresses = "public address";
        public const string PortUsers = "port check";
        public const string WriteFile = "write proxy file";
        public const string RemoveFile = "remove proxy file";
        public const string ListFiles = "list proxy files";
        public const string AcmeError = "read proxy certificate errors";
        public const string BackupAcme = "move the proxy's certificate store aside";
        public const string NetworkConnect = "Docker API network connect";
        public const string NetworkDisconnect = "Docker API network disconnect";
    }

    /// <summary>Asks a public echo service over IPv4 and IPv6 from the host; values that are not addresses of their family are dropped.</summary>
    public async Task<HostAddresses> PublicAddressesAsync(CancellationToken ct)
    {
        var output = await RunCollectingAsync(ProxyOperations.PublicAddresses, DockerScripts.PublicAddresses, Variables(), project: false,
            commandTimeout, ct, compose: false);
        var values = KeyValues(output);
        return new HostAddresses(Address(values.GetValueOrDefault(DockerScripts.Ipv4Key), AddressFamily.InterNetwork),
            Address(values.GetValueOrDefault(DockerScripts.Ipv6Key), AddressFamily.InterNetworkV6));
    }

    private static string? Address(string? text, AddressFamily family) =>
        text is { Length: > 0 } && IPAddress.TryParse(text, out var ip) && ip.AddressFamily == family ? ip.ToString() : null;

    /// <summary>The ports among <paramref name="ports"/> that a container or a process holds on the host.</summary>
    public async Task<IReadOnlyList<PortUser>> PortUsersAsync(IReadOnlyList<int> ports, CancellationToken ct)
    {
        if (ports.Any(p => p is < 1 or > 65535)) throw new ArgumentOutOfRangeException(nameof(ports), "Ports are 1–65535.");
        var variables = Variables();
        variables[DockerScripts.PortsVariable] = string.Join(' ', ports.Select(p => p.ToString(CultureInfo.InvariantCulture)));
        var output = await RunCollectingAsync(ProxyOperations.PortUsers, DockerScripts.PortUsers, variables, project: false, commandTimeout, ct,
            compose: false);
        var prefix = DockerScripts.UsedKey + KeySeparator;
        var users = new List<PortUser>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = line[prefix.Length..];
            var space = rest.IndexOf(' ');
            if (space > 0 && int.TryParse(rest[..space], NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                users.Add(new PortUser(port, Bound(rest[(space + 1)..].Trim())));
        }
        return users;
    }

    /// <summary>Writes <c>~/.timeops/docker/&lt;project&gt;/dynamic/&lt;file&gt;</c> (600, temp file then rename).</summary>
    public Task WriteProxyFileAsync(ComposeProject project, string file, string content, CancellationToken ct)
    {
        var variables = ProxyFileVariables(project, file);
        variables[DockerScripts.ContentVariable] = content;
        return RunCollectingAsync(ProxyOperations.WriteFile, DockerScripts.WriteProxyFile, variables, project: true, commandTimeout, ct, compose: false);
    }

    /// <summary>Removes the file; a missing one is fine.</summary>
    public Task RemoveProxyFileAsync(ComposeProject project, string file, CancellationToken ct) =>
        RunCollectingAsync(ProxyOperations.RemoveFile, DockerScripts.RemoveProxyFile, ProxyFileVariables(project, file), project: true, commandTimeout, ct,
            compose: false);

    /// <summary>The <c>*.yaml</c> files of the project's <c>dynamic/</c> directory (names only).</summary>
    public async Task<IReadOnlyList<string>> ListProxyFilesAsync(ComposeProject project, CancellationToken ct)
    {
        var output = await RunCollectingAsync(ProxyOperations.ListFiles, DockerScripts.ListProxyFiles, Variables(project), project: true, commandTimeout, ct,
            compose: false);
        return Values(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), DockerScripts.FileKey)
            .Where(IsValidProxyFile).ToList();
    }

    /// <summary>
    /// The proxy's last log line about <paramref name="hostname"/>'s certificate within <paramref name="since"/>; null when
    /// there is none. The hostname travels as a variable and is matched as a fixed string.
    /// </summary>
    public async Task<string?> ProxyAcmeErrorAsync(string container, string hostname, TimeSpan since, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        ArgumentException.ThrowIfNullOrWhiteSpace(hostname);
        var variables = Variables();
        variables[DockerScripts.ContainerVariable] = container;
        variables[DockerScripts.HostnameVariable] = hostname;
        variables[DockerScripts.SinceVariable] = Math.Max(1, (long)since.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        var output = await RunCollectingAsync(ProxyOperations.AcmeError, DockerScripts.ProxyAcmeError, variables, project: false, commandTimeout, ct,
            compose: false);
        var line = output.Trim();
        return line.Length == 0 ? null : Bound(line);
    }

    /// <summary>Moves the project's <c>acme/acme.json</c> aside on the host (kept as a backup); a missing file is fine.</summary>
    public Task BackupProxyAcmeAsync(ComposeProject project, CancellationToken ct) =>
        RunCollectingAsync(ProxyOperations.BackupAcme, DockerScripts.BackupProxyAcme, Variables(project), project: true, commandTimeout, ct,
            compose: false);

    private static Dictionary<string, string> ProxyFileVariables(ComposeProject project, string file)
    {
        if (!IsValidProxyFile(file)) throw new ArgumentException("Not a proxy file name.", nameof(file));
        var variables = Variables(project);
        variables[DockerScripts.FileVariable] = file;
        return variables;
    }

    /// <summary>
    /// A Docker API session over one <c>dial-stdio</c> relay (API version checked): container networks, connect and
    /// disconnect. The caller disposes it.
    /// </summary>
    public async Task<DockerApiSession> OpenApiSessionAsync(CancellationToken ct)
    {
        var connection = await OpenApiAsync(ct);
        try
        {
            await CheckApiVersionAsync(connection, ct);
            return new DockerApiSession(this, connection);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal Task<DockerApiResponse> SendApiAsync(DockerApiConnection connection, string method, string path, string? json, CancellationToken ct) =>
        SendAsync(connection, method, path, json, ct);

    internal static void EnsureApiOk(DockerApiResponse response, string operation) => EnsureOk(response, operation);

    internal static DockerCommandException ApiUnreadable(string operation) => Unreadable(operation);
}

/// <summary>Docker API calls on one relay (<see cref="DockerClient.OpenApiSessionAsync"/>); one request at a time.</summary>
public sealed partial class DockerApiSession : IAsyncDisposable
{
    private const string HostMode = "host";
    private const string AlreadyExists = "already exists";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Docker's built-in networks: a proxy never joins them (container names do not resolve on <c>bridge</c>).</summary>
    public static readonly IReadOnlySet<string> BuiltInNetworks = new HashSet<string>(StringComparer.Ordinal) { "bridge", "host", "none" };

    private readonly DockerClient _client;
    private readonly DockerApiConnection _connection;
    private const string Get = "GET";
    private const string Post = "POST";
    private const string ConnectAction = "connect";
    private const string DisconnectAction = "disconnect";
    private const string AliasesProperty = "Aliases";

    /// <summary>Requests leave out empty parts (a connect without aliases sends no endpoint config).</summary>
    private static readonly JsonSerializerOptions RequestJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    internal DockerApiSession(DockerClient client, DockerApiConnection connection)
    {
        _client = client;
        _connection = connection;
    }

    /// <summary>The container's networking; null when there is no such container.</summary>
    public async Task<ContainerNetworks?> InspectNetworksAsync(string container, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}/containers/{Uri.EscapeDataString(container)}/json",
            null, ct);
        if (response.Status == 404) return null;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ContainerInspect);
        var body = JsonSerializer.Deserialize<InspectBody>(response.Body, Json);
        if (body?.Id is not { Length: > 0 } id) throw DockerClient.ApiUnreadable(DockerClient.Operations.ContainerInspect);
        var mode = body.HostConfig?.NetworkMode ?? "";
        var networks = (body.NetworkSettings?.Networks?.Keys.ToList() ?? []).Where(n => !BuiltInNetworks.Contains(n)).Order(StringComparer.Ordinal).ToList();
        return new ContainerNetworks(id, (body.Name ?? container).TrimStart('/'), body.State?.Running == true, mode == HostMode ? HostMode : mode, networks);
    }

    /// <summary>
    /// Makes sure <paramref name="network"/> exists: an existing network (TimeOps' or one made by hand) is used as it is and
    /// nothing else happens; a missing one is created (<see cref="DockerNetworks.Driver"/>, TimeOps' label). A create
    /// answering "already exists" (another run or the installer created it meanwhile) is not an error.
    /// </summary>
    public async Task<NetworkEnsured> EnsureNetworkAsync(string network, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(network);
        var found = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}/networks/{Uri.EscapeDataString(network)}", null, ct);
        if (found.Status is >= 200 and < 300) return new NetworkEnsured(false);
        if (found.Status != 404) DockerClient.EnsureApiOk(found, DockerClient.Operations.NetworkInspect);

        var body = JsonSerializer.Serialize(new NetworkCreateRequest(network, DockerNetworks.Driver,
            new Dictionary<string, string> { [DockerNetworks.OwnerLabel] = DockerNetworks.OwnerValue }, CheckDuplicate: true));
        var created = await _client.SendApiAsync(_connection, Post, $"{DockerApiConnection.ApiPrefix}/networks/create", body, ct);
        if (created.Status is 409 || (created.Status is >= 400 and < 500 && created.Body.Contains(AlreadyExists, StringComparison.OrdinalIgnoreCase)))
            return new NetworkEnsured(false);
        DockerClient.EnsureApiOk(created, DockerClient.Operations.NetworkCreate);
        return new NetworkEnsured(true);
    }

    /// <summary>
    /// Attaches <paramref name="container"/> to <paramref name="network"/>, answering to <paramref name="aliases"/> there
    /// (none: its name only); already attached is fine. When it is attached without every alias (attached by hand), it is
    /// detached and attached again with them.
    /// </summary>
    public async Task ConnectNetworkAsync(string network, string container, CancellationToken ct, IReadOnlyList<string>? aliases = null)
    {
        var response = await NetworkAsync(network, container, ConnectAction, aliases, ct);
        if (response.Status is 403 or 409 && response.Body.Contains(AlreadyExists, StringComparison.OrdinalIgnoreCase))
        {
            if (aliases is not { Count: > 0 } || (await AliasesOnAsync(network, container, ct)).IsSupersetOf(aliases)) return;
            await DisconnectNetworkAsync(network, container, ct);
            response = await NetworkAsync(network, container, ConnectAction, aliases, ct);
        }
        DockerClient.EnsureApiOk(response, DockerClient.ProxyOperations.NetworkConnect);
    }

    /// <summary>The aliases <paramref name="container"/> answers to on <paramref name="network"/> (empty when not attached).</summary>
    private async Task<HashSet<string>> AliasesOnAsync(string network, string container, CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}/containers/{Uri.EscapeDataString(container)}/json",
            null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ContainerInspect);
        var body = JsonSerializer.Deserialize<InspectBody>(response.Body, Json);
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        if (body?.NetworkSettings?.Networks?.TryGetValue(network, out var endpoint) == true
            && endpoint.ValueKind == JsonValueKind.Object
            && endpoint.TryGetProperty(AliasesProperty, out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var alias in list.EnumerateArray())
                if (alias.GetString() is { } value) aliases.Add(value);
        return aliases;
    }

    /// <summary>Detaches; a missing network or a container not attached is fine.</summary>
    public async Task DisconnectNetworkAsync(string network, string container, CancellationToken ct)
    {
        var response = await NetworkAsync(network, container, DisconnectAction, null, ct);
        if (response.Status is 404 or 403) return;
        DockerClient.EnsureApiOk(response, DockerClient.ProxyOperations.NetworkDisconnect);
    }

    private Task<DockerApiResponse> NetworkAsync(string network, string container, string action, IReadOnlyList<string>? aliases, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(network);
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        var request = aliases is { Count: > 0 }
            ? new NetworkRequest(container, new EndpointConfig([.. aliases]))
            : new NetworkRequest(container, null);
        return _client.SendApiAsync(_connection, Post, $"{DockerApiConnection.ApiPrefix}/networks/{Uri.EscapeDataString(network)}/{action}",
            JsonSerializer.Serialize(request, RequestJson), ct);
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private sealed record InspectBody(string? Id, string? Name, InspectState? State, InspectHostConfig? HostConfig, InspectNetworkSettings? NetworkSettings);

    private sealed record InspectState(bool? Running);

    private sealed record InspectHostConfig(string? NetworkMode);

    private sealed record InspectNetworkSettings(Dictionary<string, JsonElement>? Networks);

    private sealed record NetworkRequest(
        [property: JsonPropertyName("Container")] string Container,
        [property: JsonPropertyName("EndpointConfig")] EndpointConfig? EndpointConfig);

    private sealed record EndpointConfig([property: JsonPropertyName("Aliases")] List<string> Aliases);

    private sealed record NetworkCreateRequest(
        [property: JsonPropertyName("Name")] string Name,
        [property: JsonPropertyName("Driver")] string Driver,
        [property: JsonPropertyName("Labels")] Dictionary<string, string> Labels,
        [property: JsonPropertyName("CheckDuplicate")] bool CheckDuplicate);
}
