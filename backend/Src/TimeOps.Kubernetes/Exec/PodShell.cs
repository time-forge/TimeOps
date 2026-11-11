using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Kubernetes.Exec;

/// <summary>Which container of which pod a shell runs in.</summary>
public sealed record PodShellTarget(string Namespace, string Pod, string Container);

/// <summary>Why a container cannot get a shell (<see cref="PodShell.SelectContainer"/>).</summary>
public enum PodShellRefusal
{
    None,
    /// <summary>The pod is not in phase <c>Running</c>.</summary>
    PodNotRunning,
    /// <summary>The container is not one of the pod's (init containers are not offered).</summary>
    ContainerNotFound,
    /// <summary>The container exists but is not running (waiting, crashed, terminated).</summary>
    ContainerNotRunning,
}

/// <summary>
/// An interactive shell in a container (<c>exec</c> with a TTY). Input and output are passed through only: never
/// logged or stored.
/// </summary>
public interface IPodShell : IAsyncDisposable
{
    /// <summary>Sends keystrokes (or pasted text) to the shell (stdin).</summary>
    ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct);

    /// <summary>Tells the TTY the window size changed (resize channel).</summary>
    Task ResizeAsync(int columns, int rows, CancellationToken ct);

    /// <summary>Reads the next output; returns 0 once the shell has exited or the connection closed.</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);

    /// <summary>
    /// After <see cref="ReadAsync"/> returned 0: the API server's message when the exec itself failed (e.g. the
    /// image has no <c>/bin/sh</c>); null when the shell exited normally, with any exit code.
    /// </summary>
    string? FailureMessage { get; }
}

/// <summary>Opens <see cref="IPodShell"/>s. A port so tests replace the WebSocket with a fake.</summary>
public interface IPodShellOpener
{
    /// <summary>Starts the shell over the session's credentials; the session must stay open while the shell runs.</summary>
    Task<IPodShell> OpenAsync(IClusterSession session, PodShellTarget target, int columns, int rows, CancellationToken ct);
}

/// <summary>The command and container rules of a pod shell.</summary>
public static class PodShell
{
    /// <summary>
    /// The fixed command: bash when the image has it, else sh. No user input is ever part of it; pod, container and
    /// namespace travel in the URL only.
    /// </summary>
    public static readonly IReadOnlyList<string> Command =
    [
        "/bin/sh", "-c",
        "export TERM=xterm-256color; command -v bash >/dev/null 2>&1 && exec bash || exec sh",
    ];

    /// <summary><c>kubectl</c>'s default container annotation (used when no container is asked for).</summary>
    public const string DefaultContainerAnnotation = "kubectl.kubernetes.io/default-container";
    private const string RunningPhase = "Running";
    private const string SpecField = "spec";
    private const string StatusField = "status";
    private const string PhaseField = "phase";
    private const string ContainersField = "containers";
    private const string ContainerStatusesField = "containerStatuses";
    private const string NameField = "name";
    private const string StateField = "state";
    private const string RunningField = "running";
    private const string AnnotationsField = "annotations";

    /// <summary>
    /// The container to open: <paramref name="requested"/>, else the default-container annotation, else the first one.
    /// Refuses a pod that is not running, an unknown container and a container that is not running.
    /// </summary>
    public static (PodShellRefusal Refusal, string? Container) SelectContainer(JsonObject pod, string? requested)
    {
        ArgumentNullException.ThrowIfNull(pod);
        if ((string?)pod[StatusField]?[PhaseField] != RunningPhase) return (PodShellRefusal.PodNotRunning, null);

        var names = (pod[SpecField]?[ContainersField]?.AsArray() ?? [])
            .Select(c => (string?)c?[NameField]).OfType<string>().ToList();
        var name = !string.IsNullOrWhiteSpace(requested)
            ? requested.Trim()
            : (string?)pod[Manifests.Manifest.MetadataField]?[AnnotationsField]?[DefaultContainerAnnotation] is { } annotated
              && names.Contains(annotated, StringComparer.Ordinal)
                ? annotated
                : names.FirstOrDefault();
        if (name is null || !names.Contains(name, StringComparer.Ordinal)) return (PodShellRefusal.ContainerNotFound, name);

        var running = (pod[StatusField]?[ContainerStatusesField]?.AsArray() ?? [])
            .Any(s => (string?)s?[NameField] == name && s?[StateField]?[RunningField] is not null);
        return running ? (PodShellRefusal.None, name) : (PodShellRefusal.ContainerNotRunning, name);
    }
}
