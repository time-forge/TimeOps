using System.ComponentModel;
using System.Globalization;
using System.Text;
using CliWrap;

namespace TimeOps.Kubernetes.Rendering;

/// <summary>Runs the helm binary (no shell) with a timeout and an output limit; failures become <see cref="RenderException"/>.</summary>
internal sealed class HelmCli(HelmOptions options)
{
    private const string MissingFormat = "helm not found: {0} (Kubernetes:HelmPath)";
    private const string TimedOutFormat = "helm timed out after {0}s";
    private const string FailedFormat = "helm exited with {0}: {1}";
    private const string TooLargeFormat = "the chart rendered more than {0} bytes";
    private const int MaxErrorLength = 2000;
    // Error text kept before it is masked and shortened to MaxErrorLength characters (UTF-8: up to 4 bytes each).
    private const int MaxErrorBytes = MaxErrorLength * 4;

    /// <param name="mask">Values to hide in helm's error output; applied before the output is shortened.</param>
    public async Task<string> RunAsync(IReadOnlyList<string> arguments, Secrets.ValueMask mask, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        // Over the limit, the output stops helm: a chart decides how much it prints (SEC-57).
        var stdout = new BoundedOutput(options.MaxOutputBytes, stop.Cancel);
        var stderr = new BoundedOutput(MaxErrorBytes, onOverflow: null);
        CommandResult result;
        try
        {
            result = await Cli.Wrap(options.HelmPath)
                .WithArguments(arguments)
                .WithValidation(CommandResultValidation.None)
                .WithStandardOutputPipe(stdout)
                .WithStandardErrorPipe(stderr)
                .ExecuteAsync(stop.Token);
        }
        catch (Win32Exception error)
        {
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, MissingFormat, options.HelmPath), error);
        }
        catch (OperationCanceledException error) when (stdout.Overflowed && !ct.IsCancellationRequested)
        {
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, TooLargeFormat, options.MaxOutputBytes), error);
        }
        catch (OperationCanceledException error) when (!ct.IsCancellationRequested)
        {
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, TimedOutFormat, options.TimeoutSeconds), error);
        }

        if (stdout.Overflowed)
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, TooLargeFormat, options.MaxOutputBytes));
        if (result.ExitCode != 0)
        {
            var text = mask.Mask(stderr.Text().Trim());
            if (text.Length > MaxErrorLength) text = text[..MaxErrorLength];
            throw new RenderException(string.Format(CultureInfo.InvariantCulture, FailedFormat, result.ExitCode, text));
        }
        return stdout.Text();
    }

    /// <summary>Keeps at most <paramref name="limit"/> bytes. Past it: <paramref name="onOverflow"/> and stop reading, or (null) read on and drop the rest.</summary>
    private sealed class BoundedOutput(long limit, Action? onOverflow) : PipeTarget
    {
        private const int ChunkSize = 81920;
        private readonly MemoryStream _kept = new();

        public bool Overflowed { get; private set; }

        public override async Task CopyFromAsync(Stream origin, CancellationToken cancellationToken = default)
        {
            var chunk = new byte[ChunkSize];
            int read;
            while ((read = await origin.ReadAsync(chunk, cancellationToken)) > 0)
            {
                var room = limit - _kept.Length;
                if (read <= room)
                {
                    _kept.Write(chunk, 0, read);
                    continue;
                }
                _kept.Write(chunk, 0, (int)Math.Max(room, 0));
                Overflowed = true;
                if (onOverflow is null) continue;
                onOverflow();
                return;
            }
        }

        public string Text() => Encoding.UTF8.GetString(_kept.GetBuffer(), 0, (int)_kept.Length);
    }
}
