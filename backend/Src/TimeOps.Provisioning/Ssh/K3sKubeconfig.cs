namespace TimeOps.Provisioning.Ssh;

/// <summary>
/// Reads the k3s admin kubeconfig from a server node (root-only file, through <c>sudo -n</c>). The result is a
/// secret: callers keep it in memory for one session and never log or store it.
/// </summary>
public static class K3sKubeconfig
{
    public const string Path = "/etc/rancher/k3s/k3s.yaml";
    private const string Script = $"cat {Path}";
    private const int MaxErrorLength = 500;

    /// <param name="useSudo">False for root, which reads the file directly.</param>
    /// <exception cref="KubeconfigUnreadableException">Missing file, no passwordless sudo, ...; the message holds stderr only.</exception>
    public static async Task<string> ReadAsync(IRemoteShell shell, TimeSpan timeout, CancellationToken ct, bool useSudo = true)
    {
        var result = await shell.RunAsync(RemoteScript.Command(Script, useSudo ? RemoteScript.Sudo : RemoteScript.Shell), timeout, ct);
        if (result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.StdOut)) return result.StdOut;
        var reason = string.IsNullOrWhiteSpace(result.StdErr) ? $"exit code {result.ExitCode}" : RemoteScript.Bound(result.StdErr.Trim(), MaxErrorLength);
        throw new KubeconfigUnreadableException(useSudo ? $"Could not read {Path} with passwordless sudo: {reason}. Allow passwordless sudo (sudo -n) for the SSH user." : $"Could not read {Path}: {reason}");
    }
}

public sealed class KubeconfigUnreadableException(string message) : Exception(message);
