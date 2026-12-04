using System.Diagnostics;
using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>
/// The engine's scripts against the real Docker of this machine (a local <c>sh</c>, no SSH), to catch compose flags or
/// output formats a Docker version does not have. Opt-in: <c>TIMEOPS_DOCKER_E2E=1</c>; pulls <c>nginx:alpine</c> and
/// starts a project named <see cref="ProjectName"/>, removed at the end.
/// </summary>
public sealed class RealDockerTests : IDisposable
{
    public const string EnableVariable = "TIMEOPS_DOCKER_E2E";
    private const string ProjectName = "timeops-e2e-web";
    private const string Compose = """
        services:
          web:
            image: nginx:alpine
            healthcheck:
              test: ["CMD", "wget", "-q", "-O", "/dev/null", "http://127.0.0.1/"]
              interval: 2s
              retries: 15
        """;

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);
    private readonly string _home = Path.Combine(Path.GetTempPath(), "timeops-docker-e2e-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ComposeLifecycle_OnRealDocker_Works()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var client = new DockerClient(new LocalShell(_home), Timeout);
        var project = new ComposeProject(ProjectName);
        var lines = new List<string>();
        void Log(string line, bool _) => lines.Add(line);

        var versions = await client.CheckAsync(Ct);
        Assert.NotEmpty(versions.DockerVersion);

        var plan = await client.ValidateAsync(project, Compose, Log, Ct);
        Assert.Equal(["web"], plan.Services);
        Assert.Equal(["nginx:alpine"], plan.Images);

        await client.EnsureOwnedAsync(project, Ct);
        var fresh = await client.DryRunAsync(project, Compose, Log, Ct);
        Assert.Contains(fresh, c => c is { Kind: PlannedKind.Container, Service: "web", Action: PlannedAction.Create });
        await client.WriteAsync(project, Compose, Ct);
        try
        {
            await client.PullAsync(project, Timeout, Log, Ct);
            await client.UpAsync(project, 120, Log, Ct);
            await client.EnsureOwnedAsync(project, Ct); // now running from our own file
            var again = await client.DryRunAsync(project, Compose, Log, Ct);
            Assert.Contains(again, c => c is { Kind: PlannedKind.Container, Service: "web", Action: PlannedAction.Unchanged });
            var changed = await client.DryRunAsync(project, Compose.Replace("retries: 15", "retries: 16"), Log, Ct);
            Assert.Contains(changed, c => c is { Kind: PlannedKind.Container, Service: "web", Action: PlannedAction.Recreate });

            var running = Assert.Single(await client.PsAsync(project, Ct));
            Assert.Equal("running", running.State);
            Assert.Equal("healthy", running.Health);
        }
        finally
        {
            await client.DownAsync(project, Timeout, Log, Ct);
        }
        Assert.Empty(await client.PsAsync(project, Ct));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_home)) Directory.Delete(_home, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Runs the command in a local <c>sh</c> with the machine's PATH and a temp HOME.</summary>
    private sealed class LocalShell(string home) : IDockerShell
    {
        public async Task<int> RunAsync(string command, string stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
        {
            var start = new ProcessStartInfo("/bin/sh", ["-c", command])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment["HOME"] = home;
            // Docker Desktop keeps the compose plugin under the real ~/.docker.
            if (!start.Environment.ContainsKey("DOCKER_CONFIG"))
                start.Environment["DOCKER_CONFIG"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker");
            using var process = Process.Start(start)!;
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, false); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, true); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.StandardInput.WriteAsync(stdin);
            process.StandardInput.Close();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            await process.WaitForExitAsync(limit.Token);
            process.WaitForExit();
            return process.ExitCode;
        }
    }
}
