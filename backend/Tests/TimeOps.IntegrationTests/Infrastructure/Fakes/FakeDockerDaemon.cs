using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// Answers the Docker engine's scripts (<c>TimeOps.Docker</c>) for <see cref="FakeSshConnector.ProfileRunner"/>: decodes the
/// script's variables, recognizes the operation by its fixed body and keeps per-host projects in memory. Host prefixes:
/// <see cref="NoDockerPrefix"/> (no docker command), <see cref="ForeignPrefix"/> (every project asked for already runs from another file).
/// </summary>
public sealed partial class FakeDockerDaemon
{
    public const string NoDockerPrefix = "nodocker";
    public const string ForeignPrefix = "foreign";
    public const string DockerVersion = "27.5.1";
    public const string ComposeVersion = "2.30.0";
    /// <summary>A compose file containing it makes <c>compose up</c> fail.</summary>
    public const string FailUpMarker = "x-fail-up";
    /// <summary>A compose file containing it makes <c>compose up</c> fail after starting the containers (one unhealthy): they keep running.</summary>
    public const string UnhealthyUpMarker = "x-unhealthy-up";
    /// <summary>A compose file containing it makes <c>compose up</c> outlast the SSH command timeout (the server stops answering).</summary>
    public const string TimeoutUpMarker = "x-timeout-up";
    /// <summary>A compose file containing it makes <c>compose down</c> fail (the containers keep running).</summary>
    public const string FailDownMarker = "x-fail-down";

    /// <summary>Hosts with this prefix have ports 80 / 443 taken by a process (proxy install refuses).</summary>
    public const string BusyPortsPrefix = "busyports";
    /// <summary>The public IPv4 every host reports (TEST-NET-3).</summary>
    public const string PublicIpv4 = "203.0.113.10";
    public const string ProxyProject = "timeops-proxy";
    /// <summary>The compose project install.sh starts (TimeOps itself, service <c>timeops</c>).</summary>
    public const string InstanceProject = "timeops";
    private const string InstanceMarker = "# started by install.sh";

    private const int DockerMissingExit = 91;
    private const int ContainerMissingExit = 93;
    private const string Home = "/home/deploy";

    /// <summary>host → project → compose file written by TimeOps.</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, string>> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>host → project → env file (<c>.timeops.env</c>) written by TimeOps.</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, string>> EnvFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>host → containers stopped through the Docker API (they exist; <c>compose ps</c> shows them exited).</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, bool>> Stopped { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>host → containers removed through the Docker API (gone until the next <c>up</c>).</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, bool>> Removed { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>host → projects with running containers.</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, bool>> Running { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>host → file → content of the proxy's <c>dynamic/</c> directory.</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, string>> ProxyFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>hostname → the proxy log line about its certificate (<c>ProxyAcmeErrorAsync</c>); none = no line.</summary>
    public ConcurrentDictionary<string, string> AcmeErrors { get; } = new(StringComparer.Ordinal);

    /// <summary>Hosts whose proxy ACME store was moved aside (<c>BackupProxyAcmeAsync</c>), in order.</summary>
    public ConcurrentQueue<string> AcmeBackups { get; } = new();

    /// <summary>host → container → network → aliases: attachments made through the Docker API (<see cref="FakeDockerApi"/>);
    /// <c>compose down</c> removes the project's containers and with them their attachments.</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, ConcurrentDictionary<string, string[]>>> Attached { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The networks <paramref name="container"/> is attached to through the API (network → aliases).</summary>
    public ConcurrentDictionary<string, string[]> AttachedTo(string host, string container) =>
        Attached.GetOrAdd(host, _ => new ConcurrentDictionary<string, ConcurrentDictionary<string, string[]>>())
            .GetOrAdd(container, _ => new ConcurrentDictionary<string, string[]>());

    /// <summary>Every script the daemon saw (host, operation).</summary>
    public ConcurrentQueue<(string Host, string Operation, string Script)> Calls { get; } = new();

    [GeneratedRegex("^TIMEOPS_DOCKER_PROJECT=\"\\$\\(printf '%s' '([A-Za-z0-9+/=]*)' \\| base64 -d\\)\"$", RegexOptions.Multiline)]
    private static partial Regex ProjectLine();

    [GeneratedRegex("^TIMEOPS_DOCKER_CONTAINER=\"\\$\\(printf '%s' '([A-Za-z0-9+/=]*)' \\| base64 -d\\)\"$", RegexOptions.Multiline)]
    private static partial Regex ContainerLine();

    [GeneratedRegex("^TIMEOPS_DOCKER_HOSTNAME=\"\\$\\(printf '%s' '([A-Za-z0-9+/=]*)' \\| base64 -d\\)\"$", RegexOptions.Multiline)]
    private static partial Regex HostnameLine();

    [GeneratedRegex("^TIMEOPS_DOCKER_TAIL=\"\\$\\(printf '%s' '([A-Za-z0-9+/=]*)' \\| base64 -d\\)\"$", RegexOptions.Multiline)]
    private static partial Regex TailLine();

    [GeneratedRegex("^TIMEOPS_DOCKER_COMPOSE_B64='([A-Za-z0-9+/=]*)'$", RegexOptions.Multiline)]
    private static partial Regex ComposeLine();

    [GeneratedRegex("^TIMEOPS_DOCKER_FILE=\"\\$\\(printf '%s' '([A-Za-z0-9+/=]*)' \\| base64 -d\\)\"$", RegexOptions.Multiline)]
    private static partial Regex FileLine();

    [GeneratedRegex("^TIMEOPS_DOCKER_CONTENT_B64='([A-Za-z0-9+/=]*)'$", RegexOptions.Multiline)]
    private static partial Regex ContentLine();

    [GeneratedRegex("^TIMEOPS_DOCKER_ENV_B64='([A-Za-z0-9+/=]*)'$", RegexOptions.Multiline)]
    private static partial Regex EnvLine();

    /// <summary>The host's projects written by TimeOps and whether each runs (for <see cref="FakeDockerApi"/>).</summary>
    public IEnumerable<(string Project, bool Running)> Projects(string host) =>
        Files.GetValueOrDefault(host)?.Keys.Select(p => (p, Running.GetValueOrDefault(host)?.ContainsKey(p) == true)) ?? [];

    /// <summary>
    /// The container of <paramref name="project"/> (as <c>compose ps</c> lists it) while the project is up and the container
    /// was not removed; <c>Stopped</c> = stopped through the Docker API. Null when there is none.
    /// </summary>
    public (string Service, string Container, string Image, bool Stopped)? RunningContainer(string host, string project)
    {
        if (Running.GetValueOrDefault(host)?.ContainsKey(project) != true) return null;
        var line = System.Text.Json.JsonDocument.Parse(PsLine(project, Files.GetValueOrDefault(host)?.GetValueOrDefault(project) ?? "")).RootElement;
        var container = line.GetProperty("Name").GetString()!;
        if (Removed.GetValueOrDefault(host)?.ContainsKey(container) == true) return null;
        return (line.GetProperty("Service").GetString()!, container, line.GetProperty("Image").GetString()!,
            Stopped.GetValueOrDefault(host)?.ContainsKey(container) == true);
    }

    /// <summary>A new <c>up</c> or a <c>down</c> recreates or removes the project's containers: the API's stops and removals are forgotten.</summary>
    private void ForgetApiChanges(string host, string project)
    {
        foreach (var set in new[] { Stopped.GetValueOrDefault(host), Removed.GetValueOrDefault(host) })
            if (set is not null)
                foreach (var container in set.Keys.Where(c => c.StartsWith(project + "-", StringComparison.Ordinal)))
                    set.TryRemove(container, out _);
    }

    /// <summary>
    /// The mounts a project's compose file declares (<c>- source:/path</c> list items): a named volume when the source is a
    /// plain name (the volume <c>&lt;project&gt;_&lt;name&gt;</c>), else a bind mount (<c>./dir</c> under the project directory).
    /// </summary>
    public IReadOnlyList<(string Source, string Destination, bool Volume)> DeclaredMounts(string host, string project)
    {
        var compose = Files.GetValueOrDefault(host)?.GetValueOrDefault(project);
        if (compose is null || compose == InstanceMarker) return [];
        return [.. MountLine().Matches(compose).Select(m => m.Groups[1].Value.StartsWith('.')
            ? ($"{Home}/.timeops/docker/{project}/{m.Groups[1].Value.TrimStart('.', '/')}", m.Groups[2].Value, false)
            : ($"{project}_{m.Groups[1].Value}", m.Groups[2].Value, true))];
    }

    [GeneratedRegex("""^\s*-\s*"?([A-Za-z0-9_][A-Za-z0-9_.-]*|\./[^\s":]+):(/[^\s":]*)""", RegexOptions.Multiline)]
    private static partial Regex MountLine();

    /// <summary>Runs TimeOps itself on the host, as install.sh would (compose project <c>timeops</c>, not written by TimeOps).</summary>
    public void StartInstance(string host)
    {
        Files.GetOrAdd(host, _ => new ConcurrentDictionary<string, string>())[InstanceProject] = InstanceMarker;
        Running.GetOrAdd(host, _ => new ConcurrentDictionary<string, bool>())[InstanceProject] = true;
    }

    public static bool IsDockerScript(string script) => script.Contains("command -v docker", StringComparison.Ordinal);

    public (int Exit, string Output) Run(string host, string script)
    {
        var operation = Operation(script);
        Calls.Enqueue((host, operation, script));
        if (Prefix(host) == NoDockerPrefix) return (DockerMissingExit, "");
        var project = Decode(ProjectLine(), script);
        var compose = Decode(ComposeLine(), script);
        var env = Decode(EnvLine(), script);
        var envs = EnvFiles.GetOrAdd(host, _ => new ConcurrentDictionary<string, string>());
        var files = Files.GetOrAdd(host, _ => new ConcurrentDictionary<string, string>());
        var running = Running.GetOrAdd(host, _ => new ConcurrentDictionary<string, bool>());
        var ours = $"{Home}/.timeops/docker/{project}/compose.yaml";

        var proxyFiles = ProxyFiles.GetOrAdd(host, _ => new ConcurrentDictionary<string, string>());
        switch (operation)
        {
            case "acmeerror":
                return (0, AcmeErrors.GetValueOrDefault(Decode(HostnameLine(), script)!) ?? "");
            case "acmebackup":
                AcmeBackups.Enqueue(host);
                return (0, "");
            case "pubaddr":
                return (0, $"ipv4={PublicIpv4}\nipv6=");
            case "ports":
                return Prefix(host) == BusyPortsPrefix ? (0, "used=80 process nginx\nused=443 process nginx") : (0, "");
            case "proxyfile":
                proxyFiles[Decode(FileLine(), script)!] = Decode(ContentLine(), script)!;
                return (0, "");
            case "proxyrm":
                proxyFiles.TryRemove(Decode(FileLine(), script)!, out _);
                return (0, "");
            case "proxyls":
                return (0, string.Join('\n', proxyFiles.Keys.Select(f => "file=" + f)));
            case "check":
                return (0, $"docker_version={DockerVersion}\ncompose_version={ComposeVersion}\nsudo=0");
            case "dryrun":
                return running.ContainsKey(project!)
                    ? (0, $" DRY-RUN MODE -  Container {project}-web-1  Running")
                    : (0, $" DRY-RUN MODE -  Container {project}-web-1  Creating\n DRY-RUN MODE -  Container {project}-web-1  Created");
            case "validate":
                return (0, "service=web\nimage=nginx:1.27");
            case "ls":
                var projects = Prefix(host) == ForeignPrefix
                    ? $$"""[{"Name":"{{project}}","Status":"running(1)","ConfigFiles":"/srv/{{project}}/docker-compose.yml"}]"""
                    : "[" + string.Join(',', files.Keys.Select(p =>
                        $$"""{"Name":"{{p}}","Status":"running(1)","ConfigFiles":"{{Home}}/.timeops/docker/{{p}}/compose.yaml"}""")) + "]";
                return (0, $"timeops_file={ours}\n{projects}");
            case "write":
                files[project!] = compose!;
                if (env is null) envs.TryRemove(project!, out _);
                else envs[project!] = env;
                return (0, "");
            case "pull":
                return (0, "web Pulled");
            case "up":
                if (files.TryGetValue(project!, out var file) && file.Contains(FailUpMarker, StringComparison.Ordinal)) return (1, "container shop-web-1 exited (1)");
                if (file?.Contains(TimeoutUpMarker, StringComparison.Ordinal) == true)
                    throw new SshConnectException(SshFailure.Timeout, "The server did not finish the command in time.");
                running[project!] = true;
                if (file?.Contains(UnhealthyUpMarker, StringComparison.Ordinal) == true) return (1, $"container {project}-web-1 is unhealthy");
                ForgetApiChanges(host, project!);
                // Echo the env file like a container log would: the run must mask the values.
                return (0, "Container " + project + "-web-1  Healthy" + (envs.TryGetValue(project!, out var stored) ? "\nenv: " + EnvValues(stored) : ""));
            case "down":
                if (files.GetValueOrDefault(project!)?.Contains(FailDownMarker, StringComparison.Ordinal) == true) return (1, "error while removing network");
                running.TryRemove(project!, out _);
                ForgetApiChanges(host, project!);
                envs.TryRemove(project!, out _);
                if (Attached.TryGetValue(host, out var attached))
                    foreach (var gone in attached.Keys.Where(c => c.StartsWith(project + "-", StringComparison.Ordinal)))
                        attached.TryRemove(gone, out _);
                return (0, "Container " + project + "-web-1  Removed");
            case "logs":
                // A container of a running project (<project>-<service>-1) has a log; any other is missing (exit 93).
                var container = Decode(ContainerLine(), script)!;
                return running.Keys.Any(p => container.StartsWith(p + "-", StringComparison.Ordinal))
                    ? (0, $"{container} log line 1\n{container} log line 2\ntail={Decode(TailLine(), script)}")
                    : (ContainerMissingExit, "");
            case "ps":
                return running.ContainsKey(project!) ? (0, Ps(host, project!, files.GetValueOrDefault(project!) ?? "")) : (0, "");
            default:
                return (2, "unknown docker script");
        }
    }

    /// <summary>
    /// <c>compose ps</c> of a running project: a PostgreSQL template's <c>db</c> (5432, published when the file maps it), the
    /// pgAdmin template's <c>pgadmin</c> (a template with a web interface), or a <c>web</c> container published on 8080 (IPv4 and IPv6, as compose lists it). <c>Networks</c>: the project's default
    /// network and those attached through the API.
    /// </summary>
    private string Ps(string host, string project, string compose)
    {
        var line = PsLine(project, compose);
        var container = System.Text.Json.JsonDocument.Parse(line).RootElement.GetProperty("Name").GetString()!;
        if (Removed.GetValueOrDefault(host)?.ContainsKey(container) == true) return "";
        if (Stopped.GetValueOrDefault(host)?.ContainsKey(container) == true)
            line = line.Replace("\"State\":\"running\"", "\"State\":\"exited\"", StringComparison.Ordinal)
                .Replace("\"Status\":\"Up 1 second\"", "\"Status\":\"Exited (0) 1 second ago\"", StringComparison.Ordinal);
        var networks = string.Join(',', new[] { project + "_default" }.Concat(AttachedTo(host, container).Keys.Order(StringComparer.Ordinal)));
        return line[..^1] + $$""","Networks":"{{networks}}"}""";
    }

    private static string PsLine(string project, string compose)
    {
        if (compose == InstanceMarker)
            return $$"""{"Service":"timeops","Name":"{{project}}-timeops-1","Image":"ghcr.io/time-forge/timeops","State":"running","Health":"healthy","Status":"Up 1 second","Publishers":[]}""";
        if (compose.Contains("traefik:", StringComparison.Ordinal))
            return $$"""{"Service":"traefik","Name":"{{project}}-traefik-1","Image":"traefik:v3.6","State":"running","Health":"healthy","Status":"Up 1 second","Publishers":[]}""";
        if (compose.Contains("pgadmin4:", StringComparison.Ordinal))
            return $$"""{"Service":"pgadmin","Name":"{{project}}-pgadmin-1","Image":"dpage/pgadmin4:9.19.0","State":"running","Health":"healthy","Status":"Up 1 second","Publishers":[]}""";
        if (!compose.Contains("postgres:", StringComparison.Ordinal))
            return $$"""{"Service":"web","Name":"{{project}}-web-1","Image":"nginx:1.27","State":"running","Health":"","Status":"Up 1 second","Publishers":[{"URL":"0.0.0.0","TargetPort":80,"PublishedPort":8080,"Protocol":"tcp"},{"URL":"::","TargetPort":80,"PublishedPort":8080,"Protocol":"tcp"}]}""";
        var published = PostgresPort().Match(compose);
        var publisher = published.Success
            ? $$"""{"URL":"0.0.0.0","TargetPort":5432,"PublishedPort":{{published.Groups[1].Value}},"Protocol":"tcp"}"""
            : """{"URL":"","TargetPort":5432,"PublishedPort":0,"Protocol":"tcp"}""";
        return $$"""{"Service":"db","Name":"{{project}}-db-1","Image":"postgres:18-alpine","State":"running","Health":"healthy","Status":"Up 1 second","Publishers":[{{publisher}}]}""";
    }

    [GeneratedRegex("\"(\\d+):5432\"")]
    private static partial Regex PostgresPort();

    /// <summary>The values of an env file as a container sees them (the file's double-quoted escapes undone).</summary>
    private static string EnvValues(string envFile) => string.Join(' ', envFile.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line[(line.IndexOf('=') + 2)..^1].Replace("\\n", "\n").Replace("$$", "$").Replace("\\\"", "\"").Replace("\\\\", "\\")));

    private static string Operation(string script) =>
        script.Contains("grep -F -- \"$TIMEOPS_DOCKER_HOSTNAME\"", StringComparison.Ordinal) ? "acmeerror"
        : script.Contains(".json.bak\"", StringComparison.Ordinal) ? "acmebackup"
        : script.Contains("api.ipify.org", StringComparison.Ordinal) ? "pubaddr"
        : script.Contains("publish=$p", StringComparison.Ordinal) ? "ports"
        : script.Contains(".route.XXXXXX", StringComparison.Ordinal) ? "proxyfile"
        : script.Contains("rm -f \"$DIR/dynamic/", StringComparison.Ordinal) ? "proxyrm"
        : script.Contains("\"$DIR/dynamic\"/*.yaml", StringComparison.Ordinal) ? "proxyls"
        : script.Contains("printf 'docker_version", StringComparison.Ordinal) ? "check"
        : script.Contains("compose --dry-run", StringComparison.Ordinal) ? "dryrun"
        : script.Contains("config --services", StringComparison.Ordinal) ? "validate"
        : script.Contains("compose ls --all", StringComparison.Ordinal) ? "ls"
        : script.Contains("mktemp \"$DIR/.compose", StringComparison.Ordinal) ? "write"
        : script.Contains("pull --ignore-buildable", StringComparison.Ordinal) ? "pull"
        : script.Contains(" up -d ", StringComparison.Ordinal) ? "up"
        : script.Contains("down --remove-orphans", StringComparison.Ordinal) ? "down"
        : script.Contains("ps --all --format json", StringComparison.Ordinal) ? "ps"
        : script.Contains("$D logs \"$@\"", StringComparison.Ordinal) ? "logs"
        : "unknown";

    private static string? Decode(Regex line, string script) =>
        line.Match(script) is { Success: true } match ? Encoding.UTF8.GetString(Convert.FromBase64String(match.Groups[1].Value)) : null;

    private static string Prefix(string host) => host.Split('.')[0].ToLowerInvariant();
}
