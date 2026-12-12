using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TimeOps.Builds;

/// <summary>
/// Builds Docker images with BuildKit on one host (<c>docker buildx build</c>), through <see cref="IBuildShell"/>. Stateless:
/// persists nothing, deletes its temp files before returning, reports log lines (masked) through the callback. Every failure
/// is a <see cref="BuildException"/>; cancellation is an <see cref="OperationCanceledException"/>.
/// </summary>
public sealed partial class ImageBuilder(IBuildShell shell)
{
    public static readonly TimeSpan DefaultCheckTimeout = TimeSpan.FromSeconds(30);

    /// <summary>buildx writes its own failure summary on a line starting with this.</summary>
    private const string ErrorLinePrefix = "ERROR";
    private const string AuthsKey = "auths";
    private const string AuthKey = "auth";
    private const char CredentialSeparator = ':';

    /// <summary>Docker Hub's key in <c>config.json</c> (the CLI's own name for it).</summary>
    private const string DockerHubAuthKey = "https://index.docker.io/v1/";
    private static readonly HashSet<string> DockerHubServers = new(StringComparer.OrdinalIgnoreCase) { "docker.io", "index.docker.io", "registry-1.docker.io" };

    private const string DockerMissingMessage = "Docker is not installed on the host (no `docker` command).";
    private const string NoDaemonAccessMessage =
        "The login user cannot reach the Docker daemon: add it to the `docker` group (then log in again), or allow `sudo -n docker`.";
    private const string BuildxMissingMessage =
        "Docker buildx is missing on the host (`docker buildx version` failed). Install the docker-buildx plugin (Docker Engine 23+ ships it).";
    private const string WorkDirectoryMessage = "The build could not create its private work directory on the host.";
    private const string RunnerMessage = "The build script did not reach the host intact (exit {0}).";
    private const string FailedMessage = "The build failed (exit {0}).";
    private const string FailedWithLineMessage = "The build failed: {0}";
    private const string TimedOutMessage = "The build did not finish within {0}.";
    private const string NoImageIdMessage = "The build finished but reported no image id.";
    private const string UnreadableMessage = "The output of the builder check could not be read.";

    /// <summary>Docker server and buildx versions of the host, and whether docker is reached through sudo.</summary>
    public async Task<BuilderVersions> CheckAsync(TimeSpan timeout, CancellationToken ct)
    {
        var script = BuildScripts.Compose(BuildScripts.Check, new Dictionary<string, string>());
        var output = new List<string>();
        string? lastError = null;
        await using var stdin = new PrefixedStream(BuildScripts.Header(script), Stream.Null);
        var exit = await RunRunnerAsync(stdin, timeout, (line, isError) =>
        {
            lock (output)
            {
                if (isError) lastError = string.IsNullOrWhiteSpace(line) ? lastError : line;
                else output.Add(line);
            }
        }, ct);
        if (exit != 0) throw Failure(exit, lastError, null);
        var values = KeyValues(output);
        if (!values.TryGetValue(BuildScripts.DockerVersionKey, out var docker) || !values.TryGetValue(BuildScripts.BuildxVersionKey, out var buildx))
            throw new BuildException(BuildFailure.Failed, UnreadableMessage);
        return new BuilderVersions(docker, buildx, values.GetValueOrDefault(BuildScripts.SudoKey) == BuildScripts.Enabled);
    }

    public async Task<BuildResult> BuildAsync(BuildRequest request, Action<BuildLogLine> onLog, CancellationToken ct)
    {
        BuildRequestValidator.Validate(request);
        var started = Stopwatch.GetTimestamp();
        var mask = new SecretMask(request.Secrets.Values.Concat(request.Registry is { } r ? [r.Password, AuthValue(r)] : []));

        using var archive = await ContextArchive.CreateAsync(request.ContextPath, request.DockerfilePath, request.MaxContextBytes, ct);
        var script = BuildScripts.Compose(BuildScripts.Build, Variables(request));

        string? imageId = null, digest = null, lastError = null, lastErrorSummary = null;
        var gate = new object();
        void OnLine(string line, bool isError)
        {
            lock (gate)
            {
                if (!isError && TryValue(line, BuildScripts.ImageIdKey, out var id)) imageId = id;
                else
                {
                    if (!isError && PushedDigest(line) is { } pushed) digest = pushed;
                    var masked = mask.Apply(line);
                    if (isError && !string.IsNullOrWhiteSpace(masked))
                    {
                        lastError = masked;
                        if (masked.StartsWith(ErrorLinePrefix, StringComparison.Ordinal)) lastErrorSummary = masked;
                    }
                    onLog(new BuildLogLine(masked, isError));
                }
            }
        }

        int exit;
        await using (var stdin = new PrefixedStream(BuildScripts.Header(script), File.OpenRead(archive.FilePath)))
            exit = await RunRunnerAsync(stdin, request.Timeout, OnLine, ct);

        lock (gate)
        {
            if (exit != 0) throw Failure(exit, lastErrorSummary ?? lastError, mask);
            if (string.IsNullOrWhiteSpace(imageId)) throw new BuildException(BuildFailure.Failed, NoImageIdMessage);
            return new BuildResult(imageId.Trim(), digest, Stopwatch.GetElapsedTime(started), archive.Bytes);
        }
    }

    /// <summary>Runs the runner with <paramref name="stdin"/>; the timeout (ours, not only the shell's) becomes <see cref="BuildFailure.TimedOut"/>.</summary>
    private async Task<int> RunRunnerAsync(Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            return await shell.RunAsync(BuildScripts.Runner, stdin, timeout, onLine, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw TimedOut(timeout);
        }
        catch (TimeoutException)
        {
            throw TimedOut(timeout);
        }
    }

    private static BuildException TimedOut(TimeSpan timeout) =>
        new(BuildFailure.TimedOut, string.Format(CultureInfo.InvariantCulture, TimedOutMessage, timeout));

    private static Dictionary<string, string> Variables(BuildRequest request)
    {
        var variables = new Dictionary<string, string>
        {
            [BuildScripts.TagVariable] = request.ImageTag,
            [BuildScripts.DockerfileVariable] = request.DockerfilePath,
            [BuildScripts.TargetVariable] = request.Target ?? string.Empty,
            [BuildScripts.PlatformVariable] = request.Platform ?? string.Empty,
            [BuildScripts.OutputVariable] = request.Output == BuildOutput.Push ? BuildScripts.OutputPush : BuildScripts.OutputLoad,
            [BuildScripts.NoCacheVariable] = request.NoCache ? BuildScripts.Enabled : string.Empty,
            [BuildScripts.PullVariable] = request.Pull ? BuildScripts.Enabled : string.Empty,
        };
        if (request.BuildArgs.Count > 0) variables[BuildScripts.ArgsVariable] = BuildScripts.List(request.BuildArgs);
        if (request.Secrets.Count > 0) variables[BuildScripts.SecretsVariable] = BuildScripts.List(request.Secrets);
        if (request.Labels.Count > 0) variables[BuildScripts.LabelsVariable] = BuildScripts.List(request.Labels);
        if (request.Registry is { } registry) variables[BuildScripts.AuthVariable] = DockerConfig(registry);
        return variables;
    }

    /// <summary>A Docker <c>config.json</c> holding only this login (<c>auths.&lt;server&gt;.auth</c> = base64 of <c>user:password</c>).</summary>
    internal static string DockerConfig(RegistryLogin registry)
    {
        var server = DockerHubServers.Contains(registry.Server) ? DockerHubAuthKey : registry.Server;
        var config = new JsonObject { [AuthsKey] = new JsonObject { [server] = new JsonObject { [AuthKey] = AuthValue(registry) } } };
        return config.ToJsonString();
    }

    private static string AuthValue(RegistryLogin registry) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(registry.Username + CredentialSeparator + registry.Password));

    private static BuildException Failure(int exit, string? lastError, SecretMask? mask) => exit switch
    {
        BuildScripts.DockerMissingExit => new(BuildFailure.DockerMissing, DockerMissingMessage),
        BuildScripts.NoDaemonAccessExit => new(BuildFailure.NoDaemonAccess, NoDaemonAccessMessage),
        BuildScripts.BuildxMissingExit => new(BuildFailure.BuildxMissing, BuildxMissingMessage),
        BuildScripts.WorkDirectoryExit => new(BuildFailure.Failed, WorkDirectoryMessage),
        BuildScripts.RunnerTempExit or BuildScripts.RunnerInputExit => new(BuildFailure.Failed, string.Format(CultureInfo.InvariantCulture, RunnerMessage, exit)),
        _ when !string.IsNullOrWhiteSpace(lastError) => new(BuildFailure.Failed,
            string.Format(CultureInfo.InvariantCulture, FailedWithLineMessage, (mask?.Apply(lastError) ?? lastError).Trim())),
        _ => new(BuildFailure.Failed, string.Format(CultureInfo.InvariantCulture, FailedMessage, exit)),
    };

    /// <summary>The manifest digest <c>docker push</c> reports (<c>&lt;tag&gt;: digest: sha256:… size: N</c>); null for other lines.</summary>
    internal static string? PushedDigest(string line)
    {
        var match = PushDigest().Match(line);
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"\bdigest: (sha256:[0-9a-f]{64})\b")]
    private static partial Regex PushDigest();

    private static bool TryValue(string line, string key, out string value)
    {
        var prefix = key + BuildScripts.KeySeparator;
        if (line.StartsWith(prefix, StringComparison.Ordinal))
        {
            value = line[prefix.Length..];
            return true;
        }
        value = string.Empty;
        return false;
    }

    private static Dictionary<string, string> KeyValues(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var at = line.IndexOf(BuildScripts.KeySeparator);
            if (at > 0) values[line[..at]] = line[(at + 1)..].Trim();
        }
        return values;
    }
}
