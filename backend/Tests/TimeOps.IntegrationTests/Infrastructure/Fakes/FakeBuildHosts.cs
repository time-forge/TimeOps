using System.Collections.Concurrent;
using System.Text;
using TimeOps.Application.Features.Builds;
using TimeOps.Builds;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// <see cref="IBuildHosts"/> for tests: hosts registered by id, each answering the engine's runner like a host with
/// Docker and buildx would (check values, then a build that reads the whole context and prints an image id).
/// </summary>
public sealed class FakeBuildHosts : IBuildHosts
{
    public const string DockerVersion = "27.5.1";
    public const string BuildxVersion = "v0.20.1";
    public const string ImageId = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    public const string BuildLine = "#1 [internal] load build definition from Dockerfile";
    public const string FailureLine = "ERROR: failed to solve: process \"/bin/sh -c false\" did not complete successfully";

    // The engine's runner protocol (TimeOps.Builds BuildScripts, internal there): keep in step with it.
    private const string TagVariable = "TIMEOPS_BUILD_TAG";
    private const string LabelsVariable = "TIMEOPS_BUILD_LABELS_B64";
    private const string DockerVersionKey = "docker_version";
    private const string BuildxVersionKey = "buildx_version";
    private const string SudoKey = "sudo";
    private const string ImageIdKey = "timeops_iid";
    private const char KeySeparator = '=';

    public enum Behavior
    {
        Succeed,
        Fail,

        /// <summary>The build runs until cancelled (signals <see cref="Building"/> first).</summary>
        Hang,
    }

    private sealed record Host(string Name, Behavior Behavior);

    private readonly ConcurrentDictionary<Guid, Host> _hosts = new();

    /// <summary>Set when a <see cref="Behavior.Hang"/> build is running.</summary>
    public TaskCompletionSource Building { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Bytes of build context each build received (gzip tar), by host.</summary>
    public ConcurrentDictionary<Guid, long> ContextBytes { get; } = new();

    /// <summary>The image labels of the last build, by host (decoded from the script's list).</summary>
    public ConcurrentDictionary<Guid, IReadOnlyDictionary<string, string>> Labels { get; } = new();

    public Guid Add(string name, Behavior behavior = Behavior.Succeed)
    {
        var id = Guid.NewGuid();
        _hosts[id] = new Host(name, behavior);
        if (behavior == Behavior.Hang) Building = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return id;
    }

    public Task<BuildHostInfo?> FindAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Task.FromResult(_hosts.TryGetValue(dockerHostId, out var host) ? new BuildHostInfo(host.Name) : null);

    public Task<IBuildHostSession> OpenAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        _hosts.TryGetValue(dockerHostId, out var host)
            ? Task.FromResult<IBuildHostSession>(new Session(host.Name, new Shell(this, dockerHostId, host.Behavior)))
            : throw new BuildHostException("The Docker host no longer exists.");

    private sealed class Session(string name, IBuildShell shell) : IBuildHostSession
    {
        public string Description => name + " (fake)";

        public IBuildShell Shell { get; } = shell;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Shell(FakeBuildHosts owner, Guid hostId, Behavior behavior) : IBuildShell
    {
        public async Task<int> RunAsync(string command, Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
        {
            var script = await ReadScriptAsync(stdin, ct);
            if (!script.Contains(TagVariable, StringComparison.Ordinal))
            {
                onLine($"{DockerVersionKey}{KeySeparator}{DockerVersion}", false);
                onLine($"{BuildxVersionKey}{KeySeparator}{BuildxVersion}", false);
                onLine($"{SudoKey}{KeySeparator}", false);
                return 0;
            }

            var buffer = new byte[81920];
            long context = 0;
            int read;
            while ((read = await stdin.ReadAsync(buffer, ct)) > 0) context += read;
            owner.ContextBytes[hostId] = context;
            owner.Labels[hostId] = ReadLabels(script);
            onLine(BuildLine, true);
            switch (behavior)
            {
                case Behavior.Fail:
                    onLine(FailureLine, true);
                    return 1;
                case Behavior.Hang:
                    owner.Building.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                    return 143;
                default:
                    onLine($"{ImageIdKey}{KeySeparator}{ImageId}", false);
                    return 0;
            }
        }

        /// <summary>The script's <c>LABELS='base64(list)'</c> line: one <c>key base64(value)</c> per line.</summary>
        private static Dictionary<string, string> ReadLabels(string script)
        {
            var prefix = LabelsVariable + "='";
            var line = script.Split('\n').FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
            if (line is null) return [];
            var list = Encoding.UTF8.GetString(Convert.FromBase64String(line[prefix.Length..^1]));
            return list.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(entry => entry.Split(' ', 2))
                .ToDictionary(parts => parts[0], parts => Encoding.UTF8.GetString(Convert.FromBase64String(parts.Length > 1 ? parts[1] : string.Empty)));
        }

        /// <summary>The runner's header: the script's length on one line, then the script.</summary>
        private static async Task<string> ReadScriptAsync(Stream stdin, CancellationToken ct)
        {
            var header = new StringBuilder();
            var one = new byte[1];
            while (await stdin.ReadAsync(one, ct) == 1 && one[0] != (byte)'\n') header.Append((char)one[0]);
            var script = new byte[int.Parse(header.ToString(), System.Globalization.CultureInfo.InvariantCulture)];
            await stdin.ReadExactlyAsync(script, ct);
            return Encoding.UTF8.GetString(script);
        }
    }
}
