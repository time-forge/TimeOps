using FluentResults;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Terminal;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Docker;

/// <summary>
/// <see cref="IContainerShellOpener"/> through the Docker API relayed by the host's CLI (<c>docker system dial-stdio</c>)
/// over the host's SSH session. Registered by hand in <c>InfraSetup</c>; replace this class to change the transport.
/// </summary>
public sealed class DockerApiContainerShellOpener(DockerHostSessions sessions, ILogger<DockerApiContainerShellOpener> logger) : IContainerShellOpener
{
    public async Task<Result<ContainerShellSession>> OpenAsync(DockerHost host, string container, TerminalSize size, CancellationToken ct)
    {
        DockerSession? session = null;
        try
        {
            session = await sessions.OpenAsync(host, ct);
            var shell = await session.Client.OpenContainerShellAsync(container, size.Columns, size.Rows, ct);
            return new ContainerShellSession(new ContainerTerminalSession(shell, session, logger), shell.ContainerId);
        }
        catch (DockerCommandException error) when (error.Failure == DockerFailure.ContainerMissing)
        {
            await DisposeAsync(session);
            return DockerContainerErrors.NotFound(container, host.Name);
        }
        catch (DockerCommandException error) when (error.Failure == DockerFailure.ContainerNotRunning)
        {
            await DisposeAsync(session);
            return TerminalErrors.DockerContainerNotRunning(container);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or SshConnectException or TimeoutException
                                          or IOException)
        {
            await DisposeAsync(session);
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    private static ValueTask DisposeAsync(DockerSession? session) => session?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>
/// A container shell seen as a terminal session (like the pod shell's), owning the host's SSH session. Closing it runs
/// the shell's cleanup (processes left in the container are stopped) before the connection closes.
/// </summary>
internal sealed class ContainerTerminalSession(ContainerShell shell, DockerSession session, ILogger logger) : ITerminalSession
{
    private int _disposed;

    public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct) => shell.WriteAsync(input, ct);

    /// <summary>Fire and forget like SSH's window-change; a broken connection surfaces on the next read.</summary>
    public void Resize(TerminalSize size) =>
        _ = shell.ResizeAsync(size.Columns, size.Rows, CancellationToken.None).ContinueWith(
            t => logger.LogDebug("Container shell resize failed: {Error}", t.Exception!.InnerException?.GetType().Name),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) => shell.ReadAsync(buffer, ct);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        try
        {
            await shell.DisposeAsync();
        }
        catch (Exception error)
        {
            // Never the session's input or output: the error type only.
            logger.LogWarning("Container shell cleanup failed: {Error}", error.GetType().Name);
        }
        finally
        {
            await session.DisposeAsync();
        }
    }
}
