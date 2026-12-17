using System.Text;
using System.Text.Json;
using TimeOps.Builds.Tests.Support;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Builds.Tests;

/// <summary>The real build script in a local <c>sh</c> against <see cref="FakeDockerHost"/>.</summary>
public sealed class ImageBuilderTests : IDisposable
{
    /// <summary>Quotes, $, backticks, a comma, a tab and newlines: must reach the secret file unchanged.</summary>
    private const string TrickySecret = "p'q\"r$HOME `id` ,src=/etc/passwd\tt\nline2\\end";

    private readonly FakeDockerHost _host = new();
    private readonly TempContext _context = new TempContext().Write("Dockerfile", TempContext.SimpleDockerfile).Write("app.txt", "hello");
    private readonly List<BuildLogLine> _log = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ImageBuilder Builder(out LocalBuildShell shell)
    {
        shell = _host.CreateShell();
        return new ImageBuilder(shell);
    }

    private void Log(BuildLogLine line)
    {
        lock (_log) _log.Add(line);
    }

    [Fact]
    public async Task Build_Load_RunsBuildxWithContextFromStdin()
    {
        var builder = Builder(out var shell);
        var request = new BuildRequest(_context.Path, "shop/web:1.0")
        {
            Target = "runtime",
            Platform = "linux/amd64",
            NoCache = true,
            Pull = true,
            BuildArgs = new Dictionary<string, string> { ["VERSION"] = "1.0 beta", ["EMPTY"] = "" },
        };

        var result = await builder.BuildAsync(request, Log, Ct);

        Assert.Equal(FakeDockerHost.ImageId, result.ImageId);
        Assert.Null(result.Digest);
        Assert.Equal(TempContext.SimpleDockerfile.Length + "hello".Length, result.ContextBytes);
        Assert.Equal(
        [
            "buildx", "build", "--progress=plain", "-f", "Dockerfile", "-t", "shop/web:1.0", "--target", "runtime", "--platform", "linux/amd64",
            "--build-arg", "VERSION=1.0 beta", "--build-arg", "EMPTY=", "--no-cache", "--pull", "--load", "-",
        ], _host.Args);
        Assert.Equal(["Dockerfile", "app.txt"], (await TempContext.ReadArchiveAsync(_host.ContextArchivePath)).Keys.Order(StringComparer.Ordinal));
        // The build writes nothing of docker's into the work dir: no --config, no --iidfile (root's files could not be removed).
        Assert.DoesNotContain(_host.Calls, c => c.StartsWith("--config", StringComparison.Ordinal) && c.Contains("buildx", StringComparison.Ordinal));
        Assert.Contains(_host.Calls, c => c.StartsWith("image inspect --format {{.Id}} shop/web:1.0", StringComparison.Ordinal));
        Assert.Null(_host.ReadFile("pushed"));
        Assert.Equal([BuildScripts.Runner], shell.Commands);
        Assert.Contains(_log, l => l.Text.Contains("load build definition", StringComparison.Ordinal));
        Assert.DoesNotContain(_log, l => l.Text.StartsWith(BuildScripts.ImageIdKey, StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp)); // script file and work dir removed on the host
    }

    [Fact]
    public async Task Build_WithLabels_PassesEachAsOneArgument()
    {
        const string tricky = "a b 'c' \"d\" $HOME `id` --push";
        var request = new BuildRequest(_context.Path, "web")
        {
            Labels = new Dictionary<string, string> { ["io.timeops.build"] = "0199abcd", ["io.timeops.source"] = tricky },
        };

        await Builder(out _).BuildAsync(request, Log, Ct);

        var args = _host.Args.ToList();
        Assert.Equal("io.timeops.build=0199abcd", args[args.IndexOf("--label") + 1]);
        Assert.Contains("io.timeops.source=" + tricky, args);
        Assert.Equal(2, args.Count(a => a == "--label"));
        Assert.DoesNotContain("--push", args);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Build_WithSecrets_PassesThemAsFilesOnly()
    {
        var builder = Builder(out _);
        var request = new BuildRequest(_context.Path, "web") { Secrets = new Dictionary<string, string> { ["npm_token"] = TrickySecret, ["pw"] = "hunter22" } };

        await builder.BuildAsync(request, Log, Ct);

        Assert.Equal(TrickySecret, _host.ReadFile("secret-npm_token"));
        Assert.Equal("hunter22", _host.ReadFile("secret-pw"));
        var secretArgs = _host.Args.Where(a => a.StartsWith("id=", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, secretArgs.Count);
        Assert.All(secretArgs, a => Assert.Matches("^id=(npm_token|pw),src=.*/secret-[12]$", a));
        Assert.DoesNotContain(_host.Calls, c => c.Contains("hunter22", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Build_Push_LoadsThenPushesWithItsOwnConfig_AndReturnsDigest()
    {
        var builder = Builder(out _);
        var request = new BuildRequest(_context.Path, "ghcr.io/acme/web:1")
        {
            Output = BuildOutput.Push,
            Registry = new RegistryLogin("ghcr.io", "acme", "ghp_secret"),
        };

        var result = await builder.BuildAsync(request, Log, Ct);

        Assert.Equal(FakeDockerHost.PushedDigest, result.Digest);
        Assert.Equal(FakeDockerHost.ImageId, result.ImageId);
        Assert.Contains("--load", _host.Args);
        Assert.DoesNotContain("--push", _host.Args);
        Assert.Equal("ghcr.io/acme/web:1\n", _host.ReadFile("pushed"));
        Assert.Equal("unix:///run/fake-docker.sock", _host.ReadFile("host")); // the user's context endpoint survives --config
        using var config = JsonDocument.Parse(_host.ReadFile("config.json")!);
        var auth = config.RootElement.GetProperty("auths").GetProperty("ghcr.io").GetProperty("auth").GetString()!;
        Assert.Equal("acme:ghp_secret", Encoding.UTF8.GetString(Convert.FromBase64String(auth)));
        Assert.False(File.Exists(Path.Combine(_host.Home, ".docker", "config.json"))); // the user's own config is never written
        Assert.DoesNotContain(_log, l => l.Text.Contains("ghp_secret", StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp)); // the login file went with the work dir
    }

    [Fact]
    public async Task Build_PushDenied_FailsWithThePushError()
    {
        _host.Environment["FAKE_PUSH_FAIL"] = "1";
        var request = new BuildRequest(_context.Path, "ghcr.io/acme/web:1") { Output = BuildOutput.Push, Registry = new RegistryLogin("ghcr.io", "acme", "ghp_secret") };

        var e = await Assert.ThrowsAsync<BuildException>(() => Builder(out _).BuildAsync(request, Log, Ct));

        Assert.Equal(BuildFailure.Failed, e.Failure);
        Assert.Contains("denied", e.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp));
    }

    [Fact]
    public void DockerConfig_ForDockerHub_UsesTheCliKey()
    {
        using var config = JsonDocument.Parse(ImageBuilder.DockerConfig(new RegistryLogin("docker.io", "u", "p")));

        Assert.True(config.RootElement.GetProperty("auths").TryGetProperty("https://index.docker.io/v1/", out _));
    }

    [Fact]
    public async Task Build_DockerOnlyThroughSudo_UsesSudo()
    {
        _host.Environment["FAKE_NEEDS_SUDO"] = "1";
        _host.Environment["FAKE_SUDO_OK"] = "1";
        var builder = Builder(out _);

        await builder.BuildAsync(new BuildRequest(_context.Path, "web"), Log, Ct);

        Assert.Contains("sudo", _host.Calls);
        Assert.Contains("--load", _host.Args);
    }

    /// <summary>
    /// Through sudo docker runs as root: what it would write into the work dir (an iid file, buildx state under --config)
    /// the login user could neither read nor remove. Seen on a real host: "no image id" and a work dir left in /tmp.
    /// </summary>
    [Fact]
    public async Task Build_ThroughSudo_ReturnsTheImageId_AndLeavesNothingOnTheHost()
    {
        _host.Environment["FAKE_NEEDS_SUDO"] = "1";
        _host.Environment["FAKE_SUDO_OK"] = "1";
        var request = new BuildRequest(_context.Path, "web:1")
        {
            Output = BuildOutput.Push,
            Registry = new RegistryLogin("registry.example.com", "u", "p4ssw0rd"),
            Secrets = new Dictionary<string, string> { ["token"] = "s3cr3t-value" },
        };

        var result = await Builder(out _).BuildAsync(request, Log, Ct);

        Assert.Equal(FakeDockerHost.ImageId, result.ImageId);
        Assert.Equal(FakeDockerHost.PushedDigest, result.Digest);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp));
    }

    [Fact]
    public async Task Build_NoDaemonAccess_ThrowsNoDaemonAccess()
    {
        _host.Environment["FAKE_NEEDS_SUDO"] = "1";
        var e = await Assert.ThrowsAsync<BuildException>(() => Builder(out _).BuildAsync(new BuildRequest(_context.Path, "web"), Log, Ct));

        Assert.Equal(BuildFailure.NoDaemonAccess, e.Failure);
    }

    [Fact]
    public async Task Build_NoBuildx_ThrowsBuildxMissing()
    {
        _host.Environment["FAKE_NO_BUILDX"] = "1";
        var e = await Assert.ThrowsAsync<BuildException>(() => Builder(out _).BuildAsync(new BuildRequest(_context.Path, "web"), Log, Ct));

        Assert.Equal(BuildFailure.BuildxMissing, e.Failure);
    }

    [Fact]
    public async Task Build_NoDocker_ThrowsDockerMissing()
    {
        using var host = new FakeDockerHost(withDocker: false);
        var e = await Assert.ThrowsAsync<BuildException>(() =>
            new ImageBuilder(host.CreateShell()).BuildAsync(new BuildRequest(_context.Path, "web"), Log, Ct));

        Assert.Equal(BuildFailure.DockerMissing, e.Failure);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Build_StepFails_ReportsBuildxErrorLineMasked()
    {
        _host.Environment["FAKE_BUILD_FAIL"] = "1";
        _host.Environment["FAKE_BUILD_ECHO"] = "token=hunter22";
        var request = new BuildRequest(_context.Path, "web") { Secrets = new Dictionary<string, string> { ["pw"] = "hunter22" } };

        var e = await Assert.ThrowsAsync<BuildException>(() => Builder(out _).BuildAsync(request, Log, Ct));

        Assert.Equal(BuildFailure.Failed, e.Failure);
        Assert.StartsWith("The build failed: ERROR: failed to solve", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter22", e.Message, StringComparison.Ordinal);
        Assert.Contains(_log, l => l.Text == "#5 token=***");
        Assert.DoesNotContain(_log, l => l.Text.Contains("hunter22", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Build_InvalidRequest_DoesNotRunTheShell()
    {
        var builder = Builder(out var shell);

        var e = await Assert.ThrowsAsync<BuildException>(() => builder.BuildAsync(new BuildRequest(_context.Path, "Bad Tag"), Log, Ct));

        Assert.Equal(BuildFailure.InvalidRequest, e.Failure);
        Assert.Empty(shell.Commands);
    }

    [Fact]
    public async Task Build_OverTimeout_ThrowsTimedOutAndCleansUpOnTheHost()
    {
        _host.Environment["FAKE_BUILD_SLEEP"] = "60";
        var request = new BuildRequest(_context.Path, "web")
        {
            Timeout = TimeSpan.FromSeconds(3),
            Secrets = new Dictionary<string, string> { ["pw"] = "hunter22" },
        };
        var builder = Builder(out var shell);

        var e = await Assert.ThrowsAsync<BuildException>(() => builder.BuildAsync(request, Log, Ct));

        Assert.Equal(BuildFailure.TimedOut, e.Failure);
        AssertStoppedByTheScript(shell);
    }

    [Fact]
    public async Task Build_Cancelled_PassesTheSignalToDockerAndCleansUp()
    {
        _host.Environment["FAKE_BUILD_SLEEP"] = "60";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var builder = Builder(out var shell);
        void CancelWhenBuilding(BuildLogLine line)
        {
            Log(line);
            if (line.Text == "#3 sleeping") cts.Cancel();
        }
        var request = new BuildRequest(_context.Path, "web") { Secrets = new Dictionary<string, string> { ["pw"] = "hunter22" } };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => builder.BuildAsync(request, CancelWhenBuilding, cts.Token));

        AssertStoppedByTheScript(shell);
    }

    /// <summary>TERM alone (no tree kill) ended the run: docker got the signal, the work dir with the secrets is gone.</summary>
    private void AssertStoppedByTheScript(LocalBuildShell shell)
    {
        Assert.True(shell.ExitedAfterTerm);
        Assert.Equal("cancelled\n", _host.ReadFile("cancelled"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp));
    }

    [Fact]
    public async Task Check_ReturnsVersions()
    {
        var versions = await Builder(out _).CheckAsync(ImageBuilder.DefaultCheckTimeout, Ct);

        Assert.Equal("27.5.1", versions.DockerVersion);
        Assert.Contains("v0.20.1", versions.BuildxVersion, StringComparison.Ordinal);
        Assert.False(versions.Sudo);
    }

    [Theory]
    [InlineData("1: digest: sha256:feedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeef size: 1234",
        "sha256:feedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeef")]
    [InlineData("#5 digest: sha256:abc", null)]
    [InlineData("The push refers to repository [ghcr.io/acme/web]", null)]
    public void PushedDigest_OfPushOutput_ReturnsTheManifestDigest(string line, string? expected) =>
        Assert.Equal(expected, ImageBuilder.PushedDigest(line));

    public void Dispose()
    {
        _context.Dispose();
        _host.Dispose();
    }
}
