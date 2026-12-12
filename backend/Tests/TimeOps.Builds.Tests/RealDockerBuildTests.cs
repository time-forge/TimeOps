using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using TimeOps.Builds.Tests.Support;
using Xunit;

namespace TimeOps.Builds.Tests;

/// <summary>
/// The engine against this machine's real Docker (a local <c>sh</c>, no SSH), to catch buildx flags or output a Docker
/// version does not have. Opt-in: <c>TIMEOPS_BUILDS_E2E=1</c>; pulls <c>alpine:3.20</c>, builds images tagged
/// <c>timeops-e2e-build:&lt;random&gt;</c> and removes them at the end.
/// </summary>
public sealed class RealDockerBuildTests : IDisposable
{
    public const string EnableVariable = "TIMEOPS_BUILDS_E2E";
    private const string Secret = "e2e-s3cret-'quote'-$HOME";
    private const string Greeting = "hello from a build arg";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);
    private readonly string _tag = "timeops-e2e-build:" + Guid.NewGuid().ToString("N")[..12];
    private readonly TempContext _context = new();
    private readonly List<BuildLogLine> _log = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static void SkipUnlessEnabled() =>
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");

    private static ImageBuilder Builder() => Builder(out _);

    private static ImageBuilder Builder(out LocalBuildShell shell)
    {
        shell = new LocalBuildShell(new Dictionary<string, string>());
        return new ImageBuilder(shell);
    }

    private void Log(BuildLogLine line)
    {
        lock (_log) _log.Add(line);
    }

    [Fact]
    public async Task Build_WithBuildArgAndSecret_OnRealDocker_LoadsTheImage()
    {
        SkipUnlessEnabled();
        var secretHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Secret)));
        _context
            .Write("Dockerfile", $$"""
                FROM alpine:3.20
                ARG GREETING
                COPY app.txt /app/app.txt
                RUN echo "$GREETING" > /app/greeting
                RUN --mount=type=secret,id=token test "$(sha256sum /run/secrets/token | cut -c1-64)" = "{{secretHash}}"
                RUN --mount=type=secret,id=token echo "leaked: $(cat /run/secrets/token)"
                """)
            .Write("app.txt", "app")
            .Write("ignored.txt", "must not be sent")
            .Write(".dockerignore", "ignored.txt\n");

        var versions = await Builder().CheckAsync(ImageBuilder.DefaultCheckTimeout, Ct);
        Assert.NotEmpty(versions.BuildxVersion);

        var result = await Builder().BuildAsync(new BuildRequest(_context.Path, _tag)
        {
            NoCache = true,
            BuildArgs = new Dictionary<string, string> { ["GREETING"] = Greeting },
            Secrets = new Dictionary<string, string> { ["token"] = Secret },
            Labels = new Dictionary<string, string> { ["io.timeops.build"] = "e2e-build" },
            Timeout = Timeout,
        }, Log, Ct);

        Assert.StartsWith("sha256:", result.ImageId, StringComparison.Ordinal);
        Assert.Equal(result.ImageId, (await DockerAsync("image", "inspect", "--format", "{{.Id}}", _tag)).Trim());
        Assert.Equal("e2e-build", (await DockerAsync("image", "inspect", "--format", "{{index .Config.Labels \"io.timeops.build\"}}", _tag)).Trim());
        Assert.Equal(Greeting, (await DockerAsync("run", "--rm", _tag, "cat", "/app/greeting")).Trim());
        Assert.Equal("missing", (await DockerAsync("run", "--rm", _tag, "sh", "-c", "test -e /app/ignored.txt && echo present || echo missing")).Trim());
        Assert.Contains(_log, l => l.Text.Contains("leaked: " + SecretMask.Mask, StringComparison.Ordinal));
        Assert.DoesNotContain(_log, l => l.Text.Contains(Secret, StringComparison.Ordinal));
        Assert.DoesNotContain(Secret, await DockerAsync("history", "--no-trunc", _tag), StringComparison.Ordinal);

        // Cleanup commands on the same daemon: found by its label, removed (no container uses it: `run --rm`).
        var query = new ImageQuery(_tag[.._tag.IndexOf(':')], ["io.timeops.build=e2e-build"]);
        var listed = Assert.Single(await Builder().ListImagesAsync(query, Timeout, Ct), i => i.Reference == _tag);
        Assert.InRange(listed.CreatedAt, DateTime.UtcNow.AddMinutes(-10), DateTime.UtcNow.AddMinutes(1));
        Assert.True(Assert.Single(await Builder().RemoveImagesAsync([_tag], Timeout, Ct)).Removed);
        Assert.DoesNotContain(await Builder().ListImagesAsync(query, Timeout, Ct), i => i.Reference == _tag);
    }

    [Fact]
    public async Task Build_WithFailingStep_OnRealDocker_ThrowsFailed()
    {
        SkipUnlessEnabled();
        _context.Write("Dockerfile", "FROM alpine:3.20\nRUN echo about to fail && exit 3\n");

        var e = await Assert.ThrowsAsync<BuildException>(() =>
            Builder().BuildAsync(new BuildRequest(_context.Path, _tag) { Timeout = Timeout }, Log, Ct));

        Assert.Equal(BuildFailure.Failed, e.Failure);
        Assert.Contains("exit code: 3", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Build_Cancelled_OnRealDocker_StopsTheBuild()
    {
        SkipUnlessEnabled();
        _context.Write("Dockerfile", "FROM alpine:3.20\nRUN sleep 120\n");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var started = Stopwatch.GetTimestamp();
        void CancelOnSleep(BuildLogLine line)
        {
            Log(line);
            if (line.Text.Contains("RUN sleep 120", StringComparison.Ordinal)) cts.CancelAfter(TimeSpan.FromSeconds(2));
        }

        var builder = Builder(out var shell);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            builder.BuildAsync(new BuildRequest(_context.Path, _tag) { NoCache = true, Timeout = Timeout }, CancelOnSleep, cts.Token));

        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(90));
        Assert.True(shell.ExitedAfterTerm); // docker buildx stopped on the forwarded signal, no tree kill needed
    }

    private static async Task<string> DockerAsync(params string[] args)
    {
        var start = new ProcessStartInfo("docker", args) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return output;
    }

    public void Dispose()
    {
        _context.Dispose();
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1") return;
        using var remove = Process.Start(new ProcessStartInfo("docker", ["image", "rm", "-f", _tag]) { RedirectStandardOutput = true, RedirectStandardError = true });
        remove?.WaitForExit();
    }
}
