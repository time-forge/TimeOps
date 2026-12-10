using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeOps.Docker;

/// <summary>
/// Interactive shells in containers through the Docker API over <see cref="DockerScripts.DialStdio"/> (spec
/// 2026-12-05-docker-container-exec-design). Independent of the compose scripts: nothing here changes them.
/// </summary>
public sealed partial class DockerClient
{
    /// <summary>The shell started in the container: bash when the image has it, else sh (the same text as the pod shell's).</summary>
    public static readonly IReadOnlyList<string> ShellCommand =
    [
        "/bin/sh", "-c",
        "export TERM=xterm-256color; command -v bash >/dev/null 2>&1 && exec bash || exec sh",
    ];

    /// <summary>Marks every process of one shell session (inherited by its children), for the cleanup.</summary>
    public const string ExecMarkerVariable = "TIMEOPS_EXEC";

    private const string CleanupTargetVariable = "TIMEOPS_EXEC_TARGET";
    private const string TermVariable = "TERM=xterm-256color";

    /// <summary>
    /// Run when a session closes: Docker does not stop an exec whose client left, so <c>HUP</c> goes to every process whose
    /// environment holds the session's marker. The marker comes in as an environment variable of this exec.
    /// </summary>
    private const string CleanupScript =
        "for p in /proc/[0-9]*; do tr '\\0' '\\n' < \"$p/environ\" 2>/dev/null | grep -qx \"TIMEOPS_EXEC=$TIMEOPS_EXEC_TARGET\" " +
        "&& kill -HUP \"${p#/proc/}\" 2>/dev/null; done; exit 0";

    private const string ApiVersionHeader = "api-version";
    private const string ContainerNotRunningMessage = "Container '{0}' is not running.";
    private const string ApiTooOldMessage = "The Docker daemon is too old (API {0}; TimeOps needs {1}, Docker 20.10 or later).";
    private const string ApiFailedMessage = "The Docker API answered {0} to {1}: {2}";
    private const string ApiBrokenMessage = "The Docker API could not be reached through the host's docker CLI: {0}";
    private const string TimedOutMessage = "Opening the container shell timed out after {0} seconds.";

    private static readonly JsonSerializerOptions ApiJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Opens a shell (TTY) in a running container: checks the daemon's API version and the container, creates the exec
    /// with <see cref="ShellCommand"/>, starts it on a second relay and sets the size. The caller owns the result.
    /// </summary>
    /// <exception cref="DockerCommandException">
    /// <see cref="DockerFailure.ContainerMissing"/>, <see cref="DockerFailure.ContainerNotRunning"/>, <see cref="DockerFailure.ApiTooOld"/>,
    /// no docker / daemon access, or <see cref="DockerFailure.CommandFailed"/>.
    /// </exception>
    public async Task<ContainerShell> OpenContainerShellAsync(string container, int columns, int rows, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        // The handshake is bounded like every script (commandTimeout); the session afterwards lives as long as its owner.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(commandTimeout);
        try
        {
            return await OpenShellAsync(container, columns, rows, deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new DockerCommandException(DockerFailure.CommandFailed, string.Format(CultureInfo.InvariantCulture, TimedOutMessage, commandTimeout.TotalSeconds));
        }
    }

    private async Task<ContainerShell> OpenShellAsync(string container, int columns, int rows, CancellationToken ct)
    {
        var control = await OpenApiAsync(ct);
        DockerApiConnection? shell = null;
        try
        {
            await CheckApiVersionAsync(control, ct);
            var inspect = await SendAsync(control, "GET", $"{DockerApiConnection.ApiPrefix}/containers/{Uri.EscapeDataString(container)}/json", null, ct);
            if (inspect.Status == 404)
                throw new DockerCommandException(DockerFailure.ContainerMissing, string.Format(CultureInfo.InvariantCulture, ContainerMissingMessage, container));
            EnsureOk(inspect, Operations.ContainerInspect);
            var state = JsonSerializer.Deserialize<InspectBody>(inspect.Body, ApiJson);
            if (state?.Id is not { Length: > 0 } id) throw Unreadable(Operations.ContainerInspect);
            if (state.State?.Running != true)
                throw new DockerCommandException(DockerFailure.ContainerNotRunning,
                    string.Format(CultureInfo.InvariantCulture, ContainerNotRunningMessage, container));

            var marker = Guid.NewGuid().ToString("N");
            var created = await SendAsync(control, "POST", $"{DockerApiConnection.ApiPrefix}/containers/{id}/exec",
                JsonSerializer.Serialize(new ExecCreate(true, true, true, true, [TermVariable, $"{ExecMarkerVariable}={marker}"], ShellCommand)), ct);
            if (created.Status == 409)
                throw new DockerCommandException(DockerFailure.ContainerNotRunning,
                    string.Format(CultureInfo.InvariantCulture, ContainerNotRunningMessage, container));
            EnsureOk(created, Operations.ExecCreate);
            var execId = JsonSerializer.Deserialize<IdBody>(created.Body, ApiJson)?.Id ?? throw Unreadable(Operations.ExecCreate);

            shell = await OpenApiAsync(ct);
            var started = await SendAsync(shell, null, $"{DockerApiConnection.ApiPrefix}/exec/{execId}/start",
                JsonSerializer.Serialize(new ExecStart(false, true)), ct);
            if (started.Status is not (101 or 200)) EnsureOk(started, Operations.ExecStart);

            var result = new ContainerShell(control, shell, id, execId, marker);
            await result.ResizeAsync(columns, rows, ct);
            return result;
        }
        catch
        {
            if (shell is not null) await shell.DisposeAsync();
            await control.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Starts the cleanup exec in the container (detached) on <paramref name="control"/>: <c>HUP</c> to every process of
    /// the session marked <paramref name="marker"/>.
    /// </summary>
    internal static async Task CleanupAsync(DockerApiConnection control, string containerId, string marker, CancellationToken ct)
    {
        var created = await control.SendAsync("POST", $"{DockerApiConnection.ApiPrefix}/containers/{containerId}/exec",
            JsonSerializer.Serialize(new ExecCreate(false, true, true, false, [$"{CleanupTargetVariable}={marker}"], ["/bin/sh", "-c", CleanupScript])), ct);
        if (created.Status != 201) return; // the container is gone or stopped: nothing left to clean
        var execId = JsonSerializer.Deserialize<IdBody>(created.Body, ApiJson)?.Id;
        if (execId is null) return;
        await control.SendAsync("POST", $"{DockerApiConnection.ApiPrefix}/exec/{execId}/start", JsonSerializer.Serialize(new ExecStart(true, false)), ct);
    }

    internal static Task ResizeExecAsync(DockerApiConnection control, string execId, int columns, int rows, CancellationToken ct) =>
        control.SendAsync("POST", string.Create(CultureInfo.InvariantCulture,
            $"{DockerApiConnection.ApiPrefix}/exec/{execId}/resize?h={rows}&w={columns}"), null, ct);

    /// <summary>The exec's exit code once it ended; null while it runs or when it cannot be read.</summary>
    internal static async Task<int?> ExecExitCodeAsync(DockerApiConnection control, string execId, CancellationToken ct)
    {
        var response = await control.SendAsync("GET", $"{DockerApiConnection.ApiPrefix}/exec/{execId}/json", null, ct);
        if (response.Status != 200) return null;
        var body = JsonSerializer.Deserialize<ExecInspect>(response.Body, ApiJson);
        return body is { Running: false } ? body.ExitCode : null;
    }

    private async Task<DockerApiConnection> OpenApiAsync(CancellationToken ct) =>
        new(await shell.OpenStreamAsync(DockerScripts.DialStdio, ct));

    /// <summary>
    /// <c>GET /_ping</c>: the relay works and the daemon's API is new enough. A relay that ended at once failed in the
    /// command itself (no docker 91, no daemon access 90).
    /// </summary>
    private async Task CheckApiVersionAsync(DockerApiConnection control, CancellationToken ct)
    {
        var ping = await SendAsync(control, "GET", "/_ping", null, ct);
        EnsureOk(ping, Operations.Ping);
        if (!ping.Headers.TryGetValue(ApiVersionHeader, out var text) || !Version.TryParse(text, out var version))
            throw Unreadable(Operations.Ping);
        if (version < DockerApiConnection.MinApiVersion)
            throw new DockerCommandException(DockerFailure.ApiTooOld,
                string.Format(CultureInfo.InvariantCulture, ApiTooOldMessage, text, DockerApiConnection.MinApiVersion));
    }

    /// <param name="method">null = the hijacked exec start.</param>
    private async Task<DockerApiResponse> SendAsync(DockerApiConnection connection, string? method, string path, string? json, CancellationToken ct)
    {
        try
        {
            return method is null
                ? await connection.HijackAsync(path, json!, ct)
                : await connection.SendAsync(method, path, json, ct);
        }
        catch (DockerApiProtocolException error)
        {
            // The relay command may have failed before speaking HTTP: its exit code says why (docker missing, no access).
            await Task.Delay(TimeSpan.FromMilliseconds(100), CancellationToken.None);
            if (connection.Stream.ExitStatus is { } exit and not 0) throw Failed(Operations.DialStdio, exit, null);
            throw new DockerCommandException(DockerFailure.CommandFailed, string.Format(CultureInfo.InvariantCulture, ApiBrokenMessage, error.Message));
        }
    }

    private static void EnsureOk(DockerApiResponse response, string operation)
    {
        if (response.Status is >= 200 and < 300) return;
        var message = JsonSerializer.Deserialize<MessageBody>(response.Body.Length > 0 && response.Body.TrimStart().StartsWith('{') ? response.Body : "{}", ApiJson)
            ?.Message ?? response.Body;
        if (message.Contains(AddressPoolsExhaustedMarker, StringComparison.OrdinalIgnoreCase))
            throw new DockerCommandException(DockerFailure.AddressPoolsExhausted, AddressPoolsExhaustedMessage);
        throw new DockerCommandException(DockerFailure.CommandFailed,
            string.Format(CultureInfo.InvariantCulture, ApiFailedMessage, response.Status, operation, Bound(message.Trim())));
    }

    private sealed record InspectBody(string? Id, InspectState? State);

    private sealed record InspectState(bool? Running);

    private sealed record IdBody(string? Id);

    private sealed record MessageBody(string? Message);

    private sealed record ExecInspect(bool Running, int? ExitCode);

    private sealed record ExecCreate(
        [property: JsonPropertyName("AttachStdin")] bool AttachStdin,
        [property: JsonPropertyName("AttachStdout")] bool AttachStdout,
        [property: JsonPropertyName("AttachStderr")] bool AttachStderr,
        [property: JsonPropertyName("Tty")] bool Tty,
        [property: JsonPropertyName("Env")] IReadOnlyList<string> Env,
        [property: JsonPropertyName("Cmd")] IReadOnlyList<string> Cmd);

    private sealed record ExecStart(
        [property: JsonPropertyName("Detach")] bool Detach,
        [property: JsonPropertyName("Tty")] bool Tty);
}

/// <summary>
/// A shell running in a container (exec with a TTY): raw input and output, resize, and on dispose the cleanup of every
/// process it started (Docker keeps an exec running when its client leaves). Owns its two API relays.
/// </summary>
public sealed class ContainerShell : IAsyncDisposable
{
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(10);

    private readonly DockerApiConnection _control;
    private readonly DockerApiConnection _shell;
    private readonly string _execId;
    private readonly string _marker;
    private int _disposed;

    internal ContainerShell(DockerApiConnection control, DockerApiConnection shell, string containerId, string execId, string marker)
    {
        _control = control;
        _shell = shell;
        ContainerId = containerId;
        _execId = execId;
        _marker = marker;
    }

    /// <summary>The container's full id (for the audit log).</summary>
    public string ContainerId { get; }

    /// <summary>Output of the shell; 0 once it exited (or the connection closed).</summary>
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) => _shell.ReadRawAsync(buffer, ct);

    /// <summary>Keystrokes and pastes, as typed.</summary>
    public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct) => _shell.WriteRawAsync(input, ct);

    public Task ResizeAsync(int columns, int rows, CancellationToken ct) => DockerClient.ResizeExecAsync(_control, _execId, columns, rows, ct);

    /// <summary>The shell's exit code once it ended; null while it runs or when unknown.</summary>
    public Task<int?> ExitCodeAsync(CancellationToken ct) => DockerClient.ExecExitCodeAsync(_control, _execId, ct);

    /// <exception cref="DockerCommandException">The cleanup could not run (logged by the caller; the relays are closed anyway).</exception>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        await _shell.DisposeAsync();
        try
        {
            // WaitAsync bounds it even if a stuck relay ignores the token.
            using var timeout = new CancellationTokenSource(CleanupTimeout);
            await DockerClient.CleanupAsync(_control, ContainerId, _marker, timeout.Token).WaitAsync(CleanupTimeout);
        }
        finally
        {
            await _control.DisposeAsync();
        }
    }
}
