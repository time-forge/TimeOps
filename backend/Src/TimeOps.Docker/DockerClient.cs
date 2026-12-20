using System.Globalization;
using System.Text.Json;

namespace TimeOps.Docker;

/// <summary>
/// Docker and Docker Compose on one host, through fixed scripts (<see cref="DockerScripts"/>). Stateless: persists nothing
/// and reports output lines through the callbacks. Long operations (pull, up, down) stream every line; the others parse
/// their output. Every failure is a <see cref="DockerCommandException"/>.
/// </summary>
public sealed partial class DockerClient(IDockerShell shell, TimeSpan commandTimeout)
{
    private const int MaxErrorLength = 500;
    private const char KeySeparator = '=';

    private const string DockerMissingMessage = "Docker is not installed on the host (no `docker` command). Install it, e.g. with the `docker` provisioning profile.";
    private const string NoDaemonAccessMessage =
        "The login user cannot reach the Docker daemon: add it to the `docker` group (then log in again), or allow `sudo -n docker`.";
    private const string ComposeMissingMessage = "The Docker Compose plugin is missing on the host (`docker compose version` failed).";
    private const string WriteFailedMessage = "The compose file could not be written to the project directory on the host.";
    private const string ProxyDirectoryMessage =
        "The proxy's route directory (~/.timeops/docker/<proxy>/dynamic) is not writable by the SSH login user: Docker created it as root, " +
        "and sudo -n could not take it back. On the host run: sudo chown -R \"$(id -un)\" ~/.timeops/docker/*/dynamic";
    private const string ProxyAcmeMessage =
        "The proxy's certificate store (~/.timeops/docker/<proxy>/acme/acme.json) belongs to root and sudo -n is not allowed. On the host run: " +
        "sudo mv ~/.timeops/docker/<proxy>/acme/acme.json ~/.timeops/docker/<proxy>/acme/acme.json.bak, then switch again.";
    /// <summary>Docker's own error text when no address range is left for a new network (compose and the API both quote it).</summary>
    internal const string AddressPoolsExhaustedMarker = "all predefined address pools have been fully subnetted";
    internal const string AddressPoolsExhaustedMessage =
        "Docker on the host has no free address range for a new network (each compose project gets its own; Docker's default pools hold about 30). " +
        "On the host, remove unused networks with `docker network prune`, or give Docker smaller pools: run the `docker` provisioning profile " +
        "again (it adds \"default-address-pools\" to /etc/docker/daemon.json), or add it yourself, then restart Docker.";
    private const string UnreadableMessage = "The output of `{0}` could not be read (unexpected Docker version?).";
    private const string ForeignMessage =
        "A compose project named '{0}' already runs on the host from another file ({1}). TimeOps does not take over projects it did not start: rename the application or remove that project.";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private const string DefaultProtocol = "tcp";

    /// <summary>Docker and compose versions, and whether the daemon is reached through sudo.</summary>
    public async Task<DockerVersions> CheckAsync(CancellationToken ct)
    {
        var output = await RunCollectingAsync(Operations.Check, DockerScripts.Check, Variables(), project: false, commandTimeout, ct);
        var values = KeyValues(output);
        if (!values.TryGetValue(DockerScripts.DockerVersionKey, out var docker) || !values.TryGetValue(DockerScripts.ComposeVersionKey, out var compose))
            throw Unreadable(Operations.Check);
        return new DockerVersions(docker, compose, values.GetValueOrDefault(DockerScripts.SudoKey) == "1");
    }

    /// <summary><c>compose config</c> on <paramref name="compose"/> without writing anything on the host.</summary>
    public async Task<ComposePlan> ValidateAsync(ComposeProject project, string compose, string? envFile, Action<string, bool> onError, CancellationToken ct)
    {
        var output = await RunCollectingAsync(Operations.Validate, DockerScripts.Validate, Variables(project, compose, envFile), project: true, commandTimeout, ct,
            onError);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new ComposePlan(Values(lines, DockerScripts.ServiceKey), Values(lines, DockerScripts.ImageKey).Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// <c>compose up --dry-run</c> of <paramref name="compose"/> against what runs now: which containers would be created,
    /// recreated, started or removed, and which images pulled. Writes nothing on the host; every line also goes to
    /// <paramref name="onLine"/>.
    /// </summary>
    public async Task<IReadOnlyList<PlannedChange>> DryRunAsync(ComposeProject project, string compose, string? envFile, Action<string, bool> onLine,
        CancellationToken ct)
    {
        var lines = new List<string>();
        string? lastError = null;
        var script = DockerScripts.Build(DockerScripts.DryRun, Variables(project, compose, envFile), project: true);
        var exit = await shell.RunAsync(DockerScripts.Runner, script, commandTimeout, (line, isError) =>
        {
            lock (lines) lines.Add(line);
            if (isError && !line.Contains(DryRunMarker, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(line)) lastError = line;
            onLine(line, isError);
        }, ct);
        if (exit != 0) throw Failed(Operations.DryRun, exit, lastError);
        lock (lines) return ParsePlan(lines, project.Name);
    }

    private const string DryRunMarker = "DRY-RUN MODE";

    [System.Text.RegularExpressions.GeneratedRegex(@"DRY-RUN MODE -\s+(?:(Container|Network|Volume)\s+)?(\S+)\s+(\S+)\s*$")]
    private static partial System.Text.RegularExpressions.Regex DryRunLine();

    [System.Text.RegularExpressions.GeneratedRegex("^[0-9a-f]{12}_")]
    private static partial System.Text.RegularExpressions.Regex TemporaryPrefix();

    /// <summary>
    /// One change per object from compose's dry-run lines (progress verbs, several per object): the strongest action wins
    /// (<see cref="PlannedAction"/> order). Recreated containers briefly carry a <c>&lt;id&gt;_</c> prefix, removed. Unknown
    /// lines are ignored (they stay in the log).
    /// </summary>
    internal static IReadOnlyList<PlannedChange> ParsePlan(IEnumerable<string> lines, string projectName)
    {
        var changes = new Dictionary<(PlannedKind, string), PlannedAction>();
        var order = new List<(PlannedKind, string)>();
        foreach (var line in lines)
        {
            if (DryRunLine().Match(line) is not { Success: true } match) continue;
            var kind = match.Groups[1].Success ? Enum.Parse<PlannedKind>(match.Groups[1].Value) : PlannedKind.Image;
            var name = TemporaryPrefix().Replace(match.Groups[2].Value, "");
            if (ActionOf(kind, match.Groups[3].Value) is not { } action) continue;
            var key = (kind, name);
            if (!changes.TryGetValue(key, out var current)) order.Add(key);
            else if (current >= action) continue;
            changes[key] = action;
        }
        return order.Select(k => new PlannedChange(k.Item1, k.Item2, k.Item1 == PlannedKind.Container ? ServiceOf(k.Item2, projectName) : null,
            changes[k])).ToList();
    }

    private static PlannedAction? ActionOf(PlannedKind kind, string verb) => kind == PlannedKind.Image
        ? verb is DryRunVerbs.Pulling or DryRunVerbs.Pulled ? PlannedAction.Pull : null
        : verb switch
        {
            DryRunVerbs.Running => PlannedAction.Unchanged,
            DryRunVerbs.Starting or DryRunVerbs.Started => PlannedAction.Start,
            DryRunVerbs.Creating or DryRunVerbs.Created => PlannedAction.Create,
            DryRunVerbs.Recreate or DryRunVerbs.Recreated => PlannedAction.Recreate,
            DryRunVerbs.Stopping or DryRunVerbs.Stopped or DryRunVerbs.Removing or DryRunVerbs.Removed => PlannedAction.Remove,
            _ => null,
        };

    /// <summary>Progress verbs of <c>compose up --dry-run</c> (checked against Compose 2.32).</summary>
    private static class DryRunVerbs
    {
        public const string Pulling = "Pulling";
        public const string Pulled = "Pulled";
        public const string Running = "Running";
        public const string Starting = "Starting";
        public const string Started = "Started";
        public const string Creating = "Creating";
        public const string Created = "Created";
        public const string Recreate = "Recreate";
        public const string Recreated = "Recreated";
        public const string Stopping = "Stopping";
        public const string Stopped = "Stopped";
        public const string Removing = "Removing";
        public const string Removed = "Removed";
    }

    /// <summary><c>&lt;project&gt;-&lt;service&gt;-&lt;n&gt;</c> → service; a custom <c>container_name</c> has none.</summary>
    private static string? ServiceOf(string container, string projectName)
    {
        var prefix = projectName + "-";
        if (!container.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var rest = container[prefix.Length..];
        var dash = rest.LastIndexOf('-');
        return dash > 0 && rest[(dash + 1)..].All(char.IsAsciiDigit) ? rest[..dash] : null;
    }

    /// <summary>Throws <see cref="DockerFailure.ForeignProject"/> when a project of that name runs from another file.</summary>
    public async Task EnsureOwnedAsync(ComposeProject project, CancellationToken ct)
    {
        var output = await RunCollectingAsync(Operations.ListProjects, DockerScripts.ListProjects, Variables(project), project: true, commandTimeout, ct);
        var newline = output.IndexOf('\n');
        if (newline < 0) throw Unreadable(Operations.ListProjects);
        var ours = KeyValues(output[..newline]).GetValueOrDefault(DockerScripts.ComposeFileKey) ?? throw Unreadable(Operations.ListProjects);
        var existing = ParseProjects(output[(newline + 1)..]).FirstOrDefault(p => p.Name == project.Name);
        if (existing is null || string.IsNullOrEmpty(existing.ConfigFiles)) return;
        var files = existing.ConfigFiles.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (files.Length == 1 && files[0] == ours) return;
        throw new DockerCommandException(DockerFailure.ForeignProject, string.Format(CultureInfo.InvariantCulture, ForeignMessage, project.Name, existing.ConfigFiles));
    }

    /// <summary>
    /// Writes the compose file and the env file (<see cref="ComposeEnvFile"/>; null removes it) in the private project
    /// directory, mode 600, atomic renames.
    /// </summary>
    public Task WriteAsync(ComposeProject project, string compose, string? envFile, CancellationToken ct) =>
        RunCollectingAsync(Operations.Write, DockerScripts.Write, Variables(project, compose, envFile), project: true, commandTimeout, ct);

    public Task PullAsync(ComposeProject project, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct) =>
        RunStreamingAsync(Operations.Pull, DockerScripts.Pull, Variables(project), timeout, onLine, ct);

    /// <summary><c>up -d --remove-orphans --wait</c>: returns once every service runs (and is healthy when it has a check).</summary>
    public Task UpAsync(ComposeProject project, int waitSeconds, Action<string, bool> onLine, CancellationToken ct)
    {
        var variables = Variables(project);
        variables[DockerScripts.WaitVariable] = waitSeconds.ToString(CultureInfo.InvariantCulture);
        return RunStreamingAsync(Operations.Up, DockerScripts.Up, variables, TimeSpan.FromSeconds(waitSeconds) + commandTimeout, onLine, ct);
    }

    /// <summary><c>down --remove-orphans</c>; volumes and the project directory stay.</summary>
    public Task DownAsync(ComposeProject project, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct) =>
        RunStreamingAsync(Operations.Down, DockerScripts.Down, Variables(project), timeout, onLine, ct);

    /// <summary>The project's containers, stopped ones included; empty when nothing runs.</summary>
    public async Task<IReadOnlyList<ContainerInfo>> PsAsync(ComposeProject project, CancellationToken ct)
    {
        var output = await RunCollectingAsync(Operations.Ps, DockerScripts.Ps, Variables(project), project: true, commandTimeout, ct);
        try
        {
            return ParseContainers(output);
        }
        catch (JsonException)
        {
            throw Unreadable(Operations.Ps);
        }
    }

    /// <summary>
    /// Compose prints one JSON object per line (2.21+) or one JSON array (older 2.x); both are read. Fields compose leaves
    /// out are empty.
    /// </summary>
    internal static IReadOnlyList<ContainerInfo> ParseContainers(string output)
    {
        var trimmed = output.Trim();
        if (trimmed.Length == 0) return [];
        var items = trimmed.StartsWith('[')
            ? JsonSerializer.Deserialize<List<PsEntry>>(trimmed, Json) ?? []
            : trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(l => l.StartsWith('{'))
                .Select(l => JsonSerializer.Deserialize<PsEntry>(l, Json)!)
                .ToList();
        return items.Select(e => new ContainerInfo(e.Service ?? "", e.Name ?? "", e.Image ?? "", e.State ?? "", e.Health ?? "", e.Status ?? "")
            {
                Ports = ParsePorts(e.Publishers),
                Networks = ParseNetworks(e.Networks),
            })
            .OrderBy(c => c.Service, StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Compose lists a port once per host address (<c>0.0.0.0</c> and <c>::</c>); duplicates are kept, the caller picks.
    /// A port without a target (never printed by compose) is skipped.
    /// </summary>
    private static IReadOnlyList<PortInfo> ParsePorts(List<PsPublisher>? publishers) =>
        publishers is null
            ? []
            : publishers.Where(p => p.TargetPort > 0)
                .Select(p => new PortInfo(p.PublishedPort > 0 ? p.Url ?? "" : "", p.PublishedPort > 0 ? p.PublishedPort : null, p.TargetPort,
                    string.IsNullOrEmpty(p.Protocol) ? DefaultProtocol : p.Protocol))
                .ToList();

    internal static IReadOnlyList<ComposeProjectInfo> ParseProjects(string output)
    {
        var trimmed = output.Trim();
        if (trimmed.Length == 0) return [];
        try
        {
            var items = trimmed.StartsWith('[')
                ? JsonSerializer.Deserialize<List<LsEntry>>(trimmed, Json) ?? []
                : trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(l => l.StartsWith('{')).Select(l => JsonSerializer.Deserialize<LsEntry>(l, Json)!).ToList();
            return items.Select(e => new ComposeProjectInfo(e.Name ?? "", e.Status ?? "", e.ConfigFiles ?? "")).ToList();
        }
        catch (JsonException)
        {
            throw Unreadable(Operations.ListProjects);
        }
    }

    private sealed record PsEntry(string? Service, string? Name, string? Image, string? State, string? Health, string? Status,
        List<PsPublisher>? Publishers, string? Networks);

    /// <summary>compose prints <c>Networks</c> as one comma-separated string (empty when stopped).</summary>
    private static IReadOnlyList<string> ParseNetworks(string? networks) =>
        (networks ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(n => !DockerApiSession.BuiltInNetworks.Contains(n))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    private sealed record PsPublisher(string? Url, int TargetPort, int PublishedPort, string? Protocol);

    private sealed record LsEntry(string? Name, string? Status, string? ConfigFiles);

    private async Task<string> RunCollectingAsync(string operation, string body, Dictionary<string, string> variables, bool project, TimeSpan timeout,
        CancellationToken ct, Action<string, bool>? onError = null, bool compose = true)
    {
        var stdout = new List<string>();
        string? lastError = null;
        var script = DockerScripts.Build(body, variables, project, compose);
        var exit = await shell.RunAsync(DockerScripts.Runner, script, timeout, (line, isError) =>
        {
            if (isError)
            {
                if (!string.IsNullOrWhiteSpace(line)) lastError = line;
                onError?.Invoke(line, true);
            }
            else
            {
                lock (stdout) stdout.Add(line);
            }
        }, ct);
        if (exit != 0) throw Failed(operation, exit, lastError);
        lock (stdout) return string.Join('\n', stdout);
    }

    private async Task RunStreamingAsync(string operation, string body, Dictionary<string, string> variables, TimeSpan timeout,
        Action<string, bool> onLine, CancellationToken ct)
    {
        string? lastError = null;
        var script = DockerScripts.Build(body, variables, project: true);
        var exit = await shell.RunAsync(DockerScripts.Runner, script, timeout, (line, isError) =>
        {
            if (isError && !string.IsNullOrWhiteSpace(line)) lastError = line;
            onLine(line, isError);
        }, ct);
        if (exit != 0) throw Failed(operation, exit, lastError);
    }

    private static Dictionary<string, string> Variables(ComposeProject? project = null, string? compose = null, string? envFile = null)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        if (project is not null) variables[DockerScripts.ProjectVariable] = project.Name;
        if (compose is not null) variables[DockerScripts.ComposeVariable] = compose;
        if (!string.IsNullOrEmpty(envFile)) variables[DockerScripts.EnvVariable] = envFile;
        return variables;
    }

    private static DockerCommandException Failed(string operation, int exit, string? lastError) => exit switch
    {
        DockerScripts.DockerMissingExit => new DockerCommandException(DockerFailure.DockerMissing, DockerMissingMessage),
        DockerScripts.NoDaemonAccessExit => new DockerCommandException(DockerFailure.NoDaemonAccess, NoDaemonAccessMessage),
        DockerScripts.ComposeMissingExit => new DockerCommandException(DockerFailure.ComposeMissing, ComposeMissingMessage),
        DockerScripts.WriteFailedExit => new DockerCommandException(DockerFailure.WriteFailed, WriteFailedMessage),
        DockerScripts.ContainerMissingExit => new DockerCommandException(DockerFailure.ContainerMissing, NoSuchContainerMessage),
        DockerScripts.ProxyDirectoryExit => new DockerCommandException(DockerFailure.ProxyDirectoryUnwritable, ProxyDirectoryMessage),
        DockerScripts.ProxyAcmeExit => new DockerCommandException(DockerFailure.ProxyAcmeUnwritable, ProxyAcmeMessage),
        _ when lastError?.Contains(AddressPoolsExhaustedMarker, StringComparison.OrdinalIgnoreCase) == true =>
            new DockerCommandException(DockerFailure.AddressPoolsExhausted, AddressPoolsExhaustedMessage),
        _ => new DockerCommandException(DockerFailure.CommandFailed, lastError is null
            ? $"`{operation}` failed (exit {exit})."
            : $"`{operation}` failed (exit {exit}): {Bound(lastError.Trim())}"),
    };

    private static DockerCommandException Unreadable(string operation) =>
        new(DockerFailure.UnreadableOutput, string.Format(CultureInfo.InvariantCulture, UnreadableMessage, operation));

    private static string Bound(string text) => text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];

    private static Dictionary<string, string> KeyValues(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf(KeySeparator);
            if (separator > 0) values[line[..separator]] = line[(separator + 1)..].Trim();
        }
        return values;
    }

    private static List<string> Values(IEnumerable<string> lines, string key)
    {
        var prefix = key + KeySeparator;
        return lines.Where(l => l.StartsWith(prefix, StringComparison.Ordinal)).Select(l => l[prefix.Length..]).Where(v => v.Length > 0).ToList();
    }

    /// <summary>Operation names in messages and logs.</summary>
    public static class Operations
    {
        public const string Check = "docker version";
        public const string Validate = "docker compose config";
        public const string DryRun = "docker compose up --dry-run";
        public const string ListProjects = "docker compose ls";
        public const string Write = "write compose file";
        public const string Pull = "docker compose pull";
        public const string Up = "docker compose up";
        public const string Down = "docker compose down";
        public const string Ps = "docker compose ps";
        public const string ContainerLogs = "docker logs";
        public const string DialStdio = "docker system dial-stdio";
        public const string Ping = "Docker API ping";
        public const string ContainerInspect = "Docker API container inspect";
        public const string ContainerStats = "Docker API container stats";
        public const string ExecCreate = "Docker API exec create";
        public const string ExecStart = "Docker API exec start";
        public const string NetworkInspect = "Docker API network inspect";
        public const string NetworkCreate = "Docker API network create";
        public const string VolumeList = "Docker API volume list";
        public const string VolumeInspect = "Docker API volume inspect";
        public const string VolumeRemove = "Docker API volume remove";
        public const string VolumeSizes = "Docker API disk usage";
        public const string ContainerList = "Docker API container list";
        public const string NetworkList = "Docker API network list";
        public const string NetworkRemove = "Docker API network remove";
        public const string Info = "Docker API info";
        public const string DiskUsage = "Docker API disk usage";
        public const string BuildCachePrune = "Docker API build cache prune";
        public const string ContainerStart = "Docker API container start";
        public const string ContainerStop = "Docker API container stop";
        public const string ContainerRestart = "Docker API container restart";
        public const string ContainerRemove = "Docker API container remove";
        public const string ImageList = "Docker API image list";
        public const string ImageRemove = "Docker API image remove";
        public const string ImagePrune = "Docker API image prune";
        public const string ImageInspect = "Docker API image inspect";
        public const string ImageTag = "Docker API image tag";
        public const string ImageUntag = "Docker API image untag";
    }
}
