using System.ComponentModel;
using System.Globalization;
using System.Text;
using CliWrap;
using CliWrap.Buffered;

namespace TimeOps.Kubernetes.Rendering;

/// <summary>Runs the helm binary (no shell) with a timeout; failures become <see cref="RenderException"/>.</summary>
internal sealed class HelmCli(HelmOptions options)
{
    private const string MissingFormat = "helm not found: {0} (Kubernetes:HelmPath)";
    private const string TimedOutFormat = "helm timed out after {0}s";
    private const string FailedFormat = "helm exited with {0}: {1}";
    private const int MaxErrorLength = 2000;

    /// <param name="mask">Values to hide in helm's error output; applied before the output is shortened.</param>
    public async Task<string> RunAsync(IReadOnlyList<string> arguments, Secrets.ValueMask mask, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        BufferedCommandResult result;
        try
        {
            result = await Cli.Wrap(options.HelmPath)
                .WithArguments(arguments)
                .WithValidation(CommandResultValidation.None)
                .ExecuteBufferedAsync(Encoding.UTF8, timeout.Token);
        }
        catch (Win32Exception error)
        {
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, MissingFormat, options.HelmPath), error);
        }
        catch (OperationCanceledException error) when (!ct.IsCancellationRequested)
        {
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, TimedOutFormat, options.TimeoutSeconds), error);
        }

        if (result.ExitCode != 0)
        {
            var stderr = mask.Mask(result.StandardError.Trim());
            if (stderr.Length > MaxErrorLength) stderr = stderr[..MaxErrorLength];
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, FailedFormat, result.ExitCode, stderr));
        }
        return result.StandardOutput;
    }
}
