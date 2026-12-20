using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// The Docker API behind <c>docker system dial-stdio</c> for <see cref="FakeSshConnector"/> streams: ping, container
/// inspect, exec create / start (hijacked into an echo shell) / resize / inspect. Containers come from
/// <see cref="FakeDockerDaemon"/> (a running project's <c>&lt;project&gt;-web-1</c> / <c>-db-1</c>). Host prefixes:
/// <see cref="FakeDockerDaemon.NoDockerPrefix"/> (the relay exits 91), <see cref="OldApiPrefix"/> (API 1.40).
/// The echo shell prints <see cref="Prompt"/>, echoes input, and <c>exit N</c> ends it with code N.
/// </summary>
public sealed class FakeDockerApi(FakeDockerDaemon daemon)
{
    private readonly FakeDockerDaemon daemon = daemon;

    public const string OldApiPrefix = "oldapi";
    /// <summary>Hosts with this prefix refuse to attach a container to <c>timeops-network</c> (500).</summary>
    public const string FailJoinPrefix = "failjoin";
    private const string SharedNetwork = "timeops-network";
    public const string Prompt = "/ # ";
    private const int DockerMissingExit = 91;

    private int _execs;

    /// <summary>Execs created: id → (host, container id, marker, is the cleanup).</summary>
    public ConcurrentDictionary<string, (string Host, string ContainerId, string Marker, bool Cleanup)> Execs { get; } = new();

    /// <summary>Resizes received (exec id, columns, rows).</summary>
    public ConcurrentQueue<(string ExecId, int Columns, int Rows)> Resizes { get; } = new();

    /// <summary>Markers of the sessions a cleanup ran for.</summary>
    public ConcurrentQueue<string> CleanedMarkers { get; } = new();

    public ConcurrentDictionary<string, int?> ExitCodes { get; } = new();

    /// <summary>(host, network) → containers connected by the API (network connect / disconnect).</summary>
    public ConcurrentDictionary<(string Host, string Network), ConcurrentDictionary<string, bool>> Connections { get; } = new();

    /// <summary>(host, network) → labels: networks that exist on the host (network inspect / create).</summary>
    public ConcurrentDictionary<(string Host, string Network), Dictionary<string, string>> Networks { get; } = new();

    /// <summary>Every network create received (host, name), in order.</summary>
    public ConcurrentQueue<(string Host, string Network)> NetworkCreates { get; } = new();

    /// <summary>Everything the shells received (to check what reached the container).</summary>
    public ConcurrentQueue<string> Input { get; } = new();

    /// <summary>(host, volume) → removed through the API (<c>DELETE /volumes/{name}</c>).</summary>
    public ConcurrentDictionary<(string Host, string Volume), bool> RemovedVolumes { get; } = new();

    /// <summary>Container actions through the API, in order: (host, container, start | stop | restart | delete).</summary>
    public ConcurrentQueue<(string Host, string Container, string Action)> ContainerActions { get; } = new();

    /// <summary>Restart counts the inspect reports, by container name (0 when absent).</summary>
    public ConcurrentDictionary<string, int> RestartCounts { get; } = new();

    /// <summary>Containers whose inspect answers 404 (removed between compose ps and the inspect).</summary>
    public ConcurrentDictionary<string, bool> VanishedContainers { get; } = new();

    /// <summary>Stats reads per container name (<c>GET /containers/{name}/stats</c>).</summary>
    public ConcurrentDictionary<string, int> StatsReads { get; } = new();

    /// <summary>Memory the stats report as used: 300 MiB usage minus 100 MiB inactive page cache.</summary>
    public const long StatsMemoryUsed = 200L * 1024 * 1024;

    /// <summary>CPU the stats report: 200 ms over 2 s of 4 CPUs = 40 %.</summary>
    public const double StatsCpuPercent = 40.0;

    /// <summary>Containers whose inspect or stats request drops the SSH channel (the relay throws, as SSH.NET does).</summary>
    public ConcurrentDictionary<string, bool> DroppedChannels { get; } = new();

    /// <summary>Containers whose inspect answers 500 (the daemon fails).</summary>
    public ConcurrentDictionary<string, bool> FailingInspects { get; } = new();

    /// <summary>(host, image id) → removed through the API (delete or prune).</summary>
    public ConcurrentDictionary<(string Host, string Image), bool> RemovedImages { get; } = new();

    /// <summary>(host, image id) → tags added to it (<c>POST /images/{id}/tag</c>), besides its own name.</summary>
    public ConcurrentDictionary<(string Host, string Image), ConcurrentDictionary<string, bool>> ExtraTags { get; } = new();

    /// <summary>(host, image name) → its own name was removed as a tag (the image kept its other tags).</summary>
    public ConcurrentDictionary<(string Host, string Image), bool> UntaggedNames { get; } = new();

    /// <summary>A value of the image's <c>Env</c> in inspect: the Api must never return it.</summary>
    public const string ImageEnvSecret = "IMAGE_TOKEN=do-not-show";

    private List<string> ImageTags(string host, string image) =>
        [.. (UntaggedNames.ContainsKey((host, image)) ? [] : new[] { image })
            .Concat(ExtraTags.TryGetValue((host, ImageId(image)), out var extra) ? extra.Keys : []).Order(StringComparer.Ordinal)];

    /// <summary>(host, image id) → Docker answers 409 on delete although no container is listed (a container started meanwhile).</summary>
    public ConcurrentDictionary<(string Host, string Image), bool> ConflictingImages { get; } = new();

    /// <summary>An image every host has and no container uses (what "remove unused images" removes).</summary>
    public const string UnusedImage = "busybox:old";

    /// <summary>Hosts with this prefix answer 500 to <c>GET /info</c>; with <see cref="PoolsPrefix"/> they report <see cref="ConfiguredPool"/>.</summary>
    public const string NoInfoPrefix = "noinfo";
    public const string PoolsPrefix = "pools";
    public const string ConfiguredPool = "10.200.0.0/16";
    public const int ConfiguredPoolSize = 24;

    /// <summary>Hosts whose unused build cache was removed (<c>POST /build/prune</c>).</summary>
    public ConcurrentDictionary<string, bool> PrunedBuildCache { get; } = new();

    /// <summary>Build cache sizes: the entry a build uses, and the unused one a prune removes.</summary>
    public const long BuildCacheInUse = 100_000;
    public const long BuildCacheUnused = 300_000;

    /// <summary>The writable-layer size every container reports (<c>/system/df</c>).</summary>
    public const long ContainerRwSize = 2048;

    /// <summary>Docker's data directory every fake daemon reports.</summary>
    public const string DataRoot = "/var/lib/docker";
    public const string ServerVersion = "27.5.1";

    private object Info(string host, object[]? pools)
    {
        var containers = HostContainers(host);
        return new
        {
            ServerVersion, OperatingSystem = "Ubuntu 24.04.1 LTS", KernelVersion = "6.8.0-49-generic", Driver = "overlay2",
            DockerRootDir = DataRoot, NCPU = 4, MemTotal = 8L * 1024 * 1024 * 1024,
            ContainersRunning = containers.Count(c => !c.Stopped), ContainersPaused = 0, ContainersStopped = containers.Count(c => c.Stopped),
            Images = HostImages(host).Count, DefaultAddressPools = pools,
        };
    }

    /// <summary>(host, network) → removed through the API (<c>DELETE /networks/{id}</c>).</summary>
    public ConcurrentDictionary<(string Host, string Network), bool> RemovedNetworks { get; } = new();

    /// <summary>(host, network) → Docker answers "active endpoints" on delete although no container is listed (one attached meanwhile).</summary>
    public ConcurrentDictionary<(string Host, string Network), bool> BusyNetworks { get; } = new();

    /// <summary>The fake id of a network: 64 hex digits from its name.</summary>
    public static string NetworkId(string name) => IdOf("network:" + name);

    /// <summary>The host's networks: Docker's built-in ones, each project's <c>_default</c>, those created through the API; minus the removed ones.</summary>
    private List<(string Name, Dictionary<string, string> Labels)> HostNetworks(string host)
    {
        var projectNetworks = daemon.Projects(host).Select(p => (Name: p.Project + "_default",
            Labels: new Dictionary<string, string> { ["com.docker.compose.project"] = p.Project, ["com.docker.compose.network"] = "default" }));
        var made = Networks.Where(n => n.Key.Host == host).Select(n => (Name: n.Key.Network, Labels: n.Value));
        var builtIn = new[] { "bridge", "host", "none" }.Select(n => (Name: n, Labels: new Dictionary<string, string>()));
        return [.. builtIn.Concat(projectNetworks).Concat(made).DistinctBy(n => n.Name).Where(n => !RemovedNetworks.ContainsKey((host, n.Name)))];
    }

    /// <summary>The containers (running or stopped) attached to a network of the host.</summary>
    private List<string> NetworkMembers(string host, string network) =>
        [.. HostContainers(host).Where(c => c.Project + "_default" == network || daemon.AttachedTo(host, c.Container).ContainsKey(network)).Select(c => c.Container)];

    /// <summary>A secret in every inspect body (env, command, arguments, health-check output): must never reach a response.</summary>
    public const string LeakedSecret = "leak-me-7f3a";

    /// <summary>A container's address on its project's default network, and on networks it joined.</summary>
    public const string ContainerIp = "172.18.0.2";
    public const string SharedIp = "172.20.0.5";

    /// <summary>The memory limit every inspected container reports (512 MiB).</summary>
    public const long MemoryLimit = 512L * 1024 * 1024;

    /// <summary>The size every fake image reports.</summary>
    public const long ImageSize = 1_000_000;

    /// <summary>The fake id of an image reference: <c>sha256:</c> + the SHA-256 of the reference.</summary>
    public static string ImageId(string image) =>
        "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(image)));

    /// <summary>Every container of the host's projects that exists (up and not removed), running or stopped.</summary>
    private List<(string Project, string Service, string Container, string Image, bool Stopped)> HostContainers(string host) =>
        [.. daemon.Projects(host).Select(p => (p.Project, Container: daemon.RunningContainer(host, p.Project)))
            .Where(p => p.Container is not null)
            .Select(p => (p.Project, p.Container!.Value.Service, p.Container.Value.Container, p.Container.Value.Image, p.Container.Value.Stopped))];

    /// <summary>The host's images: those of its containers and <see cref="UnusedImage"/>, minus the removed ones.</summary>
    private List<string> HostImages(string host) =>
        [.. HostContainers(host).Select(c => c.Image).Append(UnusedImage).Distinct().Where(i => !RemovedImages.ContainsKey((host, ImageId(i))))];

    /// <summary>The labels of <see cref="UnusedImage"/> (as an image TimeOps built would have); other images have none (null).</summary>
    public static readonly IReadOnlyDictionary<string, string> UnusedImageLabels = new Dictionary<string, string>
    {
        ["io.timeops.build"] = "0199a000-0000-7000-8000-000000000001",
        ["org.opencontainers.image.revision"] = "68c1b9f87c41",
    };

    /// <summary>The size every fake volume reports (<c>/system/df</c>).</summary>
    public const long VolumeSize = 4096;

    /// <summary>The project's named volumes (from its compose file) that were not removed.</summary>
    private IEnumerable<(string Name, string Destination)> VolumesOf(string host, string project) =>
        daemon.DeclaredMounts(host, project).Where(m => m.Volume && !RemovedVolumes.ContainsKey((host, m.Source))).Select(m => (m.Source, m.Destination));

    private object VolumeJson(string project, string name) => new
    {
        Name = name, Driver = "local", Mountpoint = $"/var/lib/docker/volumes/{name}/_data", CreatedAt = "2026-12-08T07:00:00Z",
        Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = project, ["com.docker.compose.volume"] = name[(project.Length + 1)..] },
    };

    /// <summary>The project owning <paramref name="volume"/> on the host (longest project name first), if any.</summary>
    private string? VolumeProject(string host, string volume) =>
        daemon.Projects(host).Select(p => p.Project).OrderByDescending(p => p.Length)
            .FirstOrDefault(p => VolumesOf(host, p).Any(v => v.Name == volume));

    /// <summary>The value of a <c>filters</c> query (<c>{"key":["value"]}</c>) for <paramref name="key"/>.</summary>
    private static string? FilterValue(string path, string key)
    {
        var query = path.Contains('?') ? path[(path.IndexOf('?') + 1)..] : "";
        var filters = query.Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == "filters");
        if (filters is null) return null;
        var json = JsonDocument.Parse(Uri.UnescapeDataString(filters[1])).RootElement;
        return json.TryGetProperty(key, out var values) ? values[0].GetString() : null;
    }

    /// <summary>The running containers <c>/containers/json</c> lists for a project label or a volume filter, with their mounts.</summary>
    private List<object> ContainerList(string host, string path)
    {
        var filtered = path.Contains("filters=", StringComparison.Ordinal);
        var projects = !filtered ? [.. daemon.Projects(host).Select(p => p.Project)]
            : FilterValue(path, "label") is { } label && label.StartsWith("com.docker.compose.project=", StringComparison.Ordinal)
            ? [label["com.docker.compose.project=".Length..]]
            : FilterValue(path, "volume") is { } volume && VolumeProject(host, volume) is { } owner ? [owner] : new List<string>();
        var list = new List<object>();
        foreach (var project in projects)
        {
            if (daemon.RunningContainer(host, project) is not { } running) continue;
            var mounts = daemon.DeclaredMounts(host, project)
                .Where(m => !m.Volume || !RemovedVolumes.ContainsKey((host, m.Source)))
                .Select(m => m.Volume
                    ? (object)new { Type = "volume", Name = m.Source, Source = $"/var/lib/docker/volumes/{m.Source}/_data", Destination = m.Destination, RW = true }
                    : new { Type = "bind", Source = m.Source, Destination = m.Destination, RW = false })
                .ToList();
            list.Add(new
            {
                Id = "id-" + running.Container, Names = new[] { "/" + running.Container },
                Image = running.Image, ImageID = ImageId(running.Image),
                State = running.Stopped ? "exited" : "running", Status = running.Stopped ? "Exited (0) 1 second ago" : "Up 1 second",
                Created = 1_765_180_800L,
                Ports = new[] { new { IP = "", PrivatePort = 80, PublicPort = 0, Type = "tcp" } },
                Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = project, ["com.docker.compose.service"] = running.Service },
                Mounts = mounts,
                NetworkSettings = new
                {
                    Networks = daemon.AttachedTo(host, running.Container).Keys
                        .ToDictionary(n => n, n => (object)new { NetworkID = NetworkId(n), IPAddress = SharedIp })
                        .Append(new KeyValuePair<string, object>(project + "_default", new { NetworkID = NetworkId(project + "_default"), IPAddress = ContainerIp }))
                        .ToDictionary(),
                },
            });
        }
        return list;
    }

    public IRemoteStream Open(string host) => new ApiStream(this, host);

    private static string Prefix(string host) => host.Split('.')[0].ToLowerInvariant();

    private static string IdOf(string container) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(container))).ToLowerInvariant();

    private sealed class ApiStream : IRemoteStream
    {
        private readonly FakeDockerApi _api;
        private readonly string _host;
        private readonly Channel<byte[]> _output = Channel.CreateUnbounded<byte[]>();
        private readonly List<byte> _input = [];
        private byte[]? _current;
        private int _offset;
        private string? _hijackedExec;
        private readonly StringBuilder _line = new();

        public ApiStream(FakeDockerApi api, string host)
        {
            _api = api;
            _host = host;
            if (Prefix(host) == FakeDockerDaemon.NoDockerPrefix)
            {
                ExitStatus = DockerMissingExit;
                _output.Writer.TryComplete();
            }
        }

        public int? ExitStatus { get; private set; }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            lock (_input)
            {
                if (_hijackedExec is not null) Shell(Encoding.UTF8.GetString(data.Span));
                else
                {
                    _input.AddRange(data.ToArray());
                    while (TryRequest()) { }
                }
            }
            return ValueTask.CompletedTask;
        }

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            if (_current is null || _offset >= _current.Length)
            {
                try
                {
                    _current = await _output.Reader.ReadAsync(ct);
                }
                catch (ChannelClosedException)
                {
                    return 0;
                }
                _offset = 0;
            }
            var n = Math.Min(buffer.Length, _current.Length - _offset);
            _current.AsMemory(_offset, n).CopyTo(buffer);
            _offset += n;
            return n;
        }

        public ValueTask DisposeAsync()
        {
            _output.Writer.TryComplete();
            ExitStatus ??= 0;
            return ValueTask.CompletedTask;
        }

        private void Send(string text) => _output.Writer.TryWrite(Encoding.UTF8.GetBytes(text));

        private void Respond(int status, string? json = null, string? extraHeaders = null)
        {
            var body = json ?? "";
            Send($"HTTP/1.1 {status} X\r\n{extraHeaders}Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
        }

        /// <summary>One complete request (head + Content-Length body) from the input, if there is one.</summary>
        private bool TryRequest()
        {
            var text = Encoding.UTF8.GetString(_input.ToArray());
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0) return false;
            var head = text[..end].Split("\r\n");
            var length = head.Where(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                .Select(h => int.Parse(h[(h.IndexOf(':') + 1)..].Trim(), CultureInfo.InvariantCulture)).FirstOrDefault();
            var headBytes = Encoding.UTF8.GetByteCount(text[..(end + 4)]);
            if (_input.Count < headBytes + length) return false;
            var body = Encoding.UTF8.GetString(_input.GetRange(headBytes, length).ToArray());
            _input.RemoveRange(0, headBytes + length);
            var parts = head[0].Split(' ');
            Handle(parts[0], parts[1], body);
            return _hijackedExec is null;
        }

        private void Handle(string method, string path, string body)
        {
            var oldApi = Prefix(_host) == OldApiPrefix;
            if (path == "/_ping")
            {
                Respond(200, "OK", $"Api-Version: {(oldApi ? "1.40" : "1.47")}\r\n");
                return;
            }
            var route = path.StartsWith("/v1.41/", StringComparison.Ordinal) ? path["/v1.41".Length..] : path;
            var segments = route.Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
            switch (segments)
            {
                case ["containers", "json"] when method == "GET":
                    Respond(200, JsonSerializer.Serialize(_api.ContainerList(_host, path)));
                    return;
                case ["volumes"] when method == "GET":
                    // A label filter = one project's volumes; none = every volume of the host.
                    var labelled = FilterValue(path, "label");
                    var volumeProjects = labelled is null
                        ? _api.daemon.Projects(_host).Select(p => p.Project).ToList()
                        : [labelled[(labelled.IndexOf('=') + 1)..]];
                    Respond(200, JsonSerializer.Serialize(new
                    {
                        Volumes = volumeProjects.SelectMany(p => _api.VolumesOf(_host, p).Select(v => _api.VolumeJson(p, v.Name))).ToList(),
                        Warnings = (string[]?)null,
                    }));
                    return;
                case ["volumes", var volumeName]:
                    var volume = Uri.UnescapeDataString(volumeName);
                    var owner = _api.VolumeProject(_host, volume);
                    if (owner is null) Respond(404, """{"message":"no such volume"}""");
                    else if (method == "GET") Respond(200, JsonSerializer.Serialize(_api.VolumeJson(owner, volume)));
                    else if (_api.daemon.RunningContainer(_host, owner) is not null) Respond(409, """{"message":"volume is in use"}""");
                    else
                    {
                        _api.RemovedVolumes[(_host, volume)] = true;
                        Respond(204);
                    }
                    return;
                case ["system", "df"]:
                    // Kinds asked by type= (none = every kind, as Docker does).
                    var types = System.Web.HttpUtility.ParseQueryString(path.Contains('?') ? path[(path.IndexOf('?') + 1)..] : "").GetValues("type") ?? [];
                    bool Wants(string type) => types.Length == 0 || types.Contains(type);
                    var dfContainers = _api.HostContainers(_host);
                    var dfImages = _api.HostImages(_host);
                    Respond(200, JsonSerializer.Serialize(new
                    {
                        LayersSize = Wants("image") ? dfImages.Count * ImageSize : (long?)null,
                        Images = Wants("image")
                            ? dfImages.Select(i => new { Size = ImageSize, SharedSize = 0L, Containers = dfContainers.Count(c => c.Image == i) }).ToList()
                            : null,
                        Containers = Wants("container")
                            ? dfContainers.Select(c => new { State = c.Stopped ? "exited" : "running", SizeRw = ContainerRwSize }).ToList()
                            : null,
                        Volumes = Wants("volume")
                            ? _api.daemon.Projects(_host).SelectMany(p => _api.VolumesOf(_host, p.Project).Select(v => new
                            {
                                v.Name,
                                UsageData = new { Size = VolumeSize, RefCount = dfContainers.Any(c => c.Project == p.Project && !c.Stopped) ? 1 : 0 },
                            })).ToList()
                            : null,
                        BuildCache = Wants("build-cache")
                            ? new[] { new { Size = BuildCacheInUse, InUse = true, Shared = false } }
                                .Concat(_api.PrunedBuildCache.ContainsKey(_host) ? [] : [new { Size = BuildCacheUnused, InUse = false, Shared = false }]).ToList()
                            : null,
                    }));
                    return;
                case ["build", "prune"] when method == "POST":
                    var hadCache = _api.PrunedBuildCache.TryAdd(_host, true);
                    Respond(200, JsonSerializer.Serialize(new { CachesDeleted = hadCache ? new[] { "cache1" } : [], SpaceReclaimed = hadCache ? BuildCacheUnused : 0 }));
                    return;
                case ["containers", var acted, var verb and ("start" or "stop" or "restart")] when method == "POST":
                    var actedName = Uri.UnescapeDataString(acted);
                    var actedOn = _api.HostContainers(_host).FirstOrDefault(c => c.Container == actedName);
                    if (actedOn.Container is null)
                    {
                        Respond(404, """{"message":"No such container"}""");
                        return;
                    }
                    var stopped = _api.daemon.Stopped.GetOrAdd(_host, _ => new ConcurrentDictionary<string, bool>());
                    if ((verb == "start" && !actedOn.Stopped) || (verb == "stop" && actedOn.Stopped))
                    {
                        Respond(304);
                        return;
                    }
                    if (verb == "stop") stopped[actedName] = true;
                    else stopped.TryRemove(actedName, out _);
                    _api.ContainerActions.Enqueue((_host, actedName, verb));
                    Respond(204);
                    return;
                case ["containers", var removedName] when method == "DELETE":
                    var removing = Uri.UnescapeDataString(removedName);
                    if (_api.HostContainers(_host).All(c => c.Container != removing))
                    {
                        Respond(404, """{"message":"No such container"}""");
                        return;
                    }
                    _api.daemon.Removed.GetOrAdd(_host, _ => new ConcurrentDictionary<string, bool>())[removing] = true;
                    _api.ContainerActions.Enqueue((_host, removing, "delete"));
                    Respond(204);
                    return;
                case ["images", "json"]:
                    Respond(200, JsonSerializer.Serialize(_api.HostImages(_host).Select(i => new
                    {
                        Id = ImageId(i), RepoTags = _api.ImageTags(_host, i), Size = ImageSize, Created = 1_765_000_000L,
                        Labels = i == UnusedImage ? UnusedImageLabels : null,
                    })));
                    return;
                case ["images", "prune"] when method == "POST":
                    var used = _api.HostContainers(_host).Select(c => ImageId(c.Image)).ToHashSet();
                    var unused = _api.HostImages(_host).Where(i => !used.Contains(ImageId(i))).ToList();
                    foreach (var image in unused) _api.RemovedImages[(_host, ImageId(image))] = true;
                    Respond(200, JsonSerializer.Serialize(new
                    {
                        ImagesDeleted = unused.Select(i => new { Deleted = ImageId(i) }), SpaceReclaimed = unused.Count * ImageSize,
                    }));
                    return;
                case ["images", var inspected, "json"] when method == "GET":
                    var inspectedId = Uri.UnescapeDataString(inspected);
                    var found = _api.HostImages(_host).FirstOrDefault(i => ImageId(i) == inspectedId);
                    if (found is null)
                    {
                        Respond(404, """{"message":"No such image"}""");
                        return;
                    }
                    Respond(200, JsonSerializer.Serialize(new
                    {
                        Id = inspectedId, RepoTags = _api.ImageTags(_host, found), RepoDigests = Array.Empty<string>(), Created = "2026-12-06T10:00:00.123456789Z",
                        Architecture = "amd64", Os = "linux", Size = ImageSize,
                        Config = new
                        {
                            Env = new[] { ImageEnvSecret }, Cmd = new[] { "serve", "--token", "do-not-show" },
                            ExposedPorts = new Dictionary<string, object> { ["80/tcp"] = new { } }, WorkingDir = "/app", User = "",
                            Labels = found == UnusedImage ? UnusedImageLabels : null,
                        },
                        RootFS = new { Type = "layers", Layers = new[] { "sha256:a", "sha256:b" } },
                    }));
                    return;
                case ["images", var tagged, "tag"] when method == "POST":
                    var taggedId = Uri.UnescapeDataString(tagged);
                    if (_api.HostImages(_host).All(i => ImageId(i) != taggedId))
                    {
                        Respond(404, """{"message":"No such image"}""");
                        return;
                    }
                    var tagQuery = System.Web.HttpUtility.ParseQueryString(path[(path.IndexOf('?') + 1)..]);
                    var newTag = $"{tagQuery["repo"]}:{tagQuery["tag"]}";
                    foreach (var other in _api.ExtraTags.Where(e => e.Key.Host == _host)) other.Value.TryRemove(newTag, out _); // Docker moves a tag
                    _api.ExtraTags.GetOrAdd((_host, taggedId), _ => new ConcurrentDictionary<string, bool>())[newTag] = true;
                    Respond(201);
                    return;
                case ["images", var reference] when method == "DELETE" && !Uri.UnescapeDataString(reference).StartsWith("sha256:", StringComparison.Ordinal):
                    var untag = Uri.UnescapeDataString(reference);
                    var tagOwner = _api.HostImages(_host).FirstOrDefault(i => _api.ImageTags(_host, i).Contains(untag));
                    if (tagOwner is null)
                    {
                        Respond(404, """{"message":"No such image"}""");
                        return;
                    }
                    if (_api.ImageTags(_host, tagOwner).Count == 1)
                    {
                        Respond(409, """{"message":"the last tag: Docker would delete the image"}""");
                        return;
                    }
                    if (untag == tagOwner) _api.UntaggedNames[(_host, tagOwner)] = true;
                    else _api.ExtraTags[(_host, ImageId(tagOwner))].TryRemove(untag, out _);
                    Respond(200, JsonSerializer.Serialize(new[] { new { Untagged = untag } }));
                    return;
                case ["images", var imageId] when method == "DELETE":
                    var removedImage = Uri.UnescapeDataString(imageId);
                    if (_api.HostImages(_host).All(i => ImageId(i) != removedImage)) Respond(404, """{"message":"No such image"}""");
                    else if (_api.ConflictingImages.ContainsKey((_host, removedImage))
                             || _api.HostContainers(_host).Any(c => !c.Stopped && ImageId(c.Image) == removedImage))
                        Respond(409, """{"message":"image is being used by running container"}""");
                    else
                    {
                        _api.RemovedImages[(_host, removedImage)] = true;
                        Respond(200, "[]");
                    }
                    return;
                case ["containers", var statsName, "stats"] when method == "GET":
                {
                    var container = Uri.UnescapeDataString(statsName);
                    if (_api.DroppedChannels.ContainsKey(container))
                        throw new SshConnectException(SshFailure.Unreachable, "The connection to the server was lost.");
                    _api.StatsReads.AddOrUpdate(container, 1, (_, n) => n + 1);
                    if (_api.ContainerRunning(_host, container) is null) Respond(404, """{"message":"No such container"}""");
                    else
                        Respond(200, $$$$"""
                            {"read":"2026-12-20T08:00:01Z",
                             "cpu_stats":{"cpu_usage":{"total_usage":400000000},"system_cpu_usage":12000000000,"online_cpus":4},
                             "precpu_stats":{"cpu_usage":{"total_usage":200000000},"system_cpu_usage":10000000000},
                             "memory_stats":{"usage":314572800,"limit":{{{{MemoryLimit}}}},"stats":{"inactive_file":104857600}}}
                            """);
                    return;
                }
                case ["containers", var name, "json"]:
                    if (_api.DroppedChannels.ContainsKey(Uri.UnescapeDataString(name)))
                        throw new SshConnectException(SshFailure.Unreachable, "The connection to the server was lost.");
                    var running = _api.ContainerRunning(_host, Uri.UnescapeDataString(name));
                    if (_api.FailingInspects.ContainsKey(Uri.UnescapeDataString(name))) Respond(500, """{"message":"daemon failed"}""");
                    else if (running is null || _api.VanishedContainers.ContainsKey(Uri.UnescapeDataString(name)))
                        Respond(404, """{"message":"No such container"}""");
                    else
                    {
                        // A project's containers are on <project>_default (compose's default network).
                        var container = Uri.UnescapeDataString(name);
                        var network = container[..container.LastIndexOf('-')];
                        network = network[..network.LastIndexOf('-')] + "_default";
                        var endpoints = new Dictionary<string, object> { [network] = new { IPAddress = ContainerIp, Aliases = Array.Empty<string>() } };
                        foreach (var (attached, aliases) in _api.daemon.AttachedTo(_host, container)) endpoints[attached] = new { Aliases = aliases };
                        var listed = _api.HostContainers(_host).FirstOrDefault(c => c.Container == container);
                        var project = network[..^"_default".Length];
                        var up = running.Value && !(listed.Container is not null && listed.Stopped);
                        Respond(200, JsonSerializer.Serialize(new
                        {
                            Id = IdOf(container),
                            Name = "/" + container,
                            Created = "2026-12-08T07:00:00.123456789Z",
                            RestartCount = _api.RestartCounts.GetValueOrDefault(container),
                            Image = listed.Image is null ? "" : ImageId(listed.Image),
                            State = new
                            {
                                Status = up ? "running" : "exited", Running = running.Value, ExitCode = up ? 0 : 137,
                                StartedAt = "2026-12-08T07:00:01Z", FinishedAt = "0001-01-01T00:00:00Z",
                                Health = new { Status = "healthy", FailingStreak = 0, Log = new[] { new { Output = LeakedSecret } } },
                            },
                            // What a real daemon returns and TimeOps must never pass on.
                            Config = new
                            {
                                Image = listed.Image ?? "",
                                Env = new[] { $"POSTGRES_PASSWORD={LeakedSecret}" },
                                Cmd = new[] { $"--password={LeakedSecret}" },
                                Entrypoint = new[] { "docker-entrypoint.sh" },
                                Labels = new Dictionary<string, string>
                                {
                                    ["com.docker.compose.project"] = project, ["com.docker.compose.service"] = listed.Service ?? "",
                                },
                            },
                            Args = new[] { $"--password={LeakedSecret}" },
                            HostConfig = new
                            {
                                NetworkMode = network, RestartPolicy = new { Name = "unless-stopped", MaximumRetryCount = 0 },
                                Memory = MemoryLimit, NanoCpus = 0L,
                            },
                            Mounts = _api.daemon.DeclaredMounts(_host, project).Select(m => m.Volume
                                ? (object)new { Type = "volume", Name = m.Source, Source = $"/var/lib/docker/volumes/{m.Source}/_data", m.Destination, RW = true }
                                : new { Type = "bind", m.Source, m.Destination, RW = false }),
                            NetworkSettings = new
                            {
                                Networks = endpoints,
                                Ports = new Dictionary<string, object?> { ["80/tcp"] = new[] { new { HostIp = "0.0.0.0", HostPort = "8080" } }, ["443/tcp"] = null },
                            },
                        }));
                    }
                    return;
                case ["networks", "create"] when method == "POST":
                    var created = JsonDocument.Parse(body).RootElement;
                    var createdName = created.GetProperty("Name").GetString()!;
                    _api.NetworkCreates.Enqueue((_host, createdName));
                    var labels = created.GetProperty("Labels").EnumerateObject().ToDictionary(l => l.Name, l => l.Value.GetString()!);
                    if (!_api.Networks.TryAdd((_host, createdName), labels))
                        Respond(409, $$"""{"message":"network with name {{createdName}} already exists"}""");
                    else Respond(201, """{"Id":"n1","Warning":""}""");
                    return;
                case ["networks"] when method == "GET":
                    Respond(200, JsonSerializer.Serialize(_api.HostNetworks(_host).Select(n => new
                    {
                        n.Name, Id = NetworkId(n.Name), Driver = n.Name is "host" or "none" ? n.Name : "bridge", Scope = "local", Internal = false,
                        Created = "2026-12-08T07:00:00Z",
                        IPAM = new { Config = n.Name is "none" or "host" ? [] : new[] { new { Subnet = "172.18.0.0/16" } } },
                        n.Labels,
                    })));
                    return;
                case ["networks", var removedNetworkId] when method == "DELETE":
                    var removedNetwork = _api.HostNetworks(_host).FirstOrDefault(n => NetworkId(n.Name) == Uri.UnescapeDataString(removedNetworkId));
                    if (removedNetwork.Name is null) Respond(404, """{"message":"network not found"}""");
                    else if (removedNetwork.Name is "bridge" or "host" or "none")
                        Respond(403, $$"""{"message":"{{removedNetwork.Name}} is a pre-defined network and cannot be removed"}""");
                    else if (_api.BusyNetworks.ContainsKey((_host, removedNetwork.Name)) || _api.NetworkMembers(_host, removedNetwork.Name).Count > 0)
                        Respond(403, $$"""{"message":"error while removing network: network {{removedNetwork.Name}} has active endpoints"}""");
                    else
                    {
                        _api.RemovedNetworks[(_host, removedNetwork.Name)] = true;
                        Respond(204);
                    }
                    return;
                case ["info"] when method == "GET":
                    if (Prefix(_host) == NoInfoPrefix) Respond(500, """{"message":"info failed"}""");
                    else if (Prefix(_host) == PoolsPrefix)
                        Respond(200, JsonSerializer.Serialize(_api.Info(_host, [new { Base = ConfiguredPool, Size = ConfiguredPoolSize }])));
                    else Respond(200, JsonSerializer.Serialize(_api.Info(_host, null)));
                    return;
                case ["networks", var inspectedNetwork] when method == "GET":
                    if (_api.Networks.ContainsKey((_host, Uri.UnescapeDataString(inspectedNetwork)))) Respond(200, """{"Id":"n1"}""");
                    else Respond(404, """{"message":"network not found"}""");
                    return;
                case ["networks", var network, var action and ("connect" or "disconnect")]:
                    var networkName = Uri.UnescapeDataString(network);
                    var connect = JsonDocument.Parse(body).RootElement;
                    var target = connect.GetProperty("Container").GetString()!;
                    if (action == "connect" && networkName == SharedNetwork && Prefix(_host) == FailJoinPrefix)
                    {
                        Respond(500, """{"message":"network sandbox join failed"}""");
                        return;
                    }
                    var members = _api.Connections.GetOrAdd((_host, networkName), _ => new ConcurrentDictionary<string, bool>());
                    var attachedTo = _api.daemon.AttachedTo(_host, target);
                    if (action == "connect")
                    {
                        if (attachedTo.ContainsKey(networkName))
                        {
                            Respond(403, $$"""{"message":"endpoint with name {{target}} already exists in network {{networkName}}"}""");
                            return;
                        }
                        members[target] = true;
                        attachedTo[networkName] = connect.TryGetProperty("EndpointConfig", out var endpoint)
                            ? [.. endpoint.GetProperty("Aliases").EnumerateArray().Select(a => a.GetString()!)]
                            : [];
                    }
                    else
                    {
                        members.TryRemove(target, out _);
                        attachedTo.TryRemove(networkName, out _);
                    }
                    Respond(200);
                    return;
                case ["containers", var id, "exec"]:
                    var request = JsonDocument.Parse(body).RootElement;
                    var env = request.GetProperty("Env").EnumerateArray().Select(e => e.GetString()!).ToList();
                    var cmd = string.Join(' ', request.GetProperty("Cmd").EnumerateArray().Select(e => e.GetString()));
                    var cleanup = cmd.Contains("kill -HUP", StringComparison.Ordinal);
                    var marker = env.Select(e => e.Split('=', 2)).FirstOrDefault(e => e[0] is "TIMEOPS_EXEC" or "TIMEOPS_EXEC_TARGET")?[1] ?? "";
                    var execId = "exec" + Interlocked.Increment(ref _api._execs).ToString(CultureInfo.InvariantCulture);
                    _api.Execs[execId] = (_host, id, marker, cleanup);
                    Respond(201, $$"""{"Id":"{{execId}}"}""");
                    return;
                case ["exec", var exec, "start"]:
                    if (JsonDocument.Parse(body).RootElement.GetProperty("Detach").GetBoolean())
                    {
                        if (_api.Execs.TryGetValue(exec, out var started) && started.Cleanup) _api.CleanedMarkers.Enqueue(started.Marker);
                        Respond(200);
                        return;
                    }
                    _hijackedExec = exec;
                    _api.ExitCodes[exec] = null;
                    Send("HTTP/1.1 101 UPGRADED\r\nConnection: Upgrade\r\nUpgrade: tcp\r\n\r\n" + Prompt);
                    return;
                case ["exec", var resized, "resize"]:
                    var query = System.Web.HttpUtility.ParseQueryString(path[(path.IndexOf('?') + 1)..]);
                    _api.Resizes.Enqueue((resized, int.Parse(query["w"]!, CultureInfo.InvariantCulture), int.Parse(query["h"]!, CultureInfo.InvariantCulture)));
                    Respond(200);
                    return;
                case ["exec", var inspected, "json"]:
                    var code = _api.ExitCodes.GetValueOrDefault(inspected);
                    Respond(200, code is { } c ? $$"""{"Running":false,"ExitCode":{{c}}}""" : """{"Running":true,"ExitCode":null}""");
                    return;
                default:
                    Respond(404, """{"message":"page not found"}""");
                    return;
            }
        }

        /// <summary>The echo shell: input comes back; a line <c>exit N</c> ends the stream with code N.</summary>
        private void Shell(string text)
        {
            _api.Input.Enqueue(text);
            Send(text);
            foreach (var ch in text)
            {
                if (ch is not ('\r' or '\n'))
                {
                    _line.Append(ch);
                    continue;
                }
                var line = _line.ToString().Trim();
                _line.Clear();
                if (line == "exit" || line.StartsWith("exit ", StringComparison.Ordinal))
                {
                    _api.ExitCodes[_hijackedExec!] = int.TryParse(line[4..].Trim(), CultureInfo.InvariantCulture, out var code) ? code : 0;
                    _output.Writer.TryComplete();
                    return;
                }
                Send(Prompt);
            }
        }
    }

    /// <summary>true = runs, false = exists (written, not running), null = no such container.</summary>
    private bool? ContainerRunning(string host, string container)
    {
        // Longest project first: "timeops-proxy-traefik-1" belongs to timeops-proxy, not timeops.
        foreach (var (project, running) in daemon.Projects(host).OrderByDescending(p => p.Project.Length))
            if (container.StartsWith(project + "-", StringComparison.Ordinal))
                return running;
        return null;
    }
}
