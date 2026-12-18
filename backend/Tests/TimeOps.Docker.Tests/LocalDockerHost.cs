using System.Diagnostics;

namespace TimeOps.Docker.Tests;

/// <summary>
/// Runs the engine's scripts in a local <c>sh</c>, with a temp <c>HOME</c> and a fake <c>docker</c> first on the
/// <c>PATH</c>. The fake records its arguments (one call per line) and answers like Docker Compose 2.30.
/// </summary>
internal sealed class LocalDockerHost : IDockerShell, IDisposable
{
    /// <summary>
    /// <c>FAKE_DOCKER_DENY=1</c>: <c>docker info</c> fails (no daemon access) and so does sudo (no sudo on the PATH);
    /// <c>FAKE_DOCKER_LS</c>: what <c>compose ls</c> prints; <c>FAKE_DOCKER_FAIL</c>: a compose subcommand that fails
    /// (with <c>FAKE_DOCKER_FAIL_MESSAGE</c> as its error line, if set);
    /// <c>FAKE_DOCKER_PUBLISHED</c>: the port container <c>edge</c> publishes (<c>ps --filter publish=</c>);
    /// <c>FAKE_DOCKER_LOGS</c>: what <c>logs</c> prints (on stderr, like a container logging to stderr);
    /// <c>FAKE_DOCKER_LOCAL_ONLY</c> / <c>FAKE_DOCKER_MISSING</c>: images (space-separated) that <c>image inspect</c> finds
    /// with no registry digest / does not find; any other image has one;
    /// <c>FAKE_DOCKER_SLEEP_ON</c>: a compose subcommand (<c>up</c>) that prints <c>#sleeping</c> and runs until a signal,
    /// then writes <c>cancelled</c> to the file <c>cancelled</c>.
    /// </summary>
    private const string FakeDocker = """
        #!/bin/sh
        echo "$*" >> "$FAKE_DOCKER_LOG"
        case "$1" in
          info) [ "${FAKE_DOCKER_DENY:-0}" = 1 ] && exit 1; exit 0 ;;
          version) echo "27.5.1"; exit 0 ;;
          container) [ "$2" = inspect ] && [ "$5" = missing ] && exit 1; echo 0123456789ab; exit 0 ;;
          ps) [ "$3" = "publish=${FAKE_DOCKER_PUBLISHED:-none}" ] && echo edge; exit 0 ;;
          image)
            if [ "$2" = inspect ]; then
              img="$5"
              case " ${FAKE_DOCKER_MISSING:-} " in *" $img "*) exit 1 ;; esac
              case " ${FAKE_DOCKER_LOCAL_ONLY:-} " in *" $img "*) echo 0; exit 0 ;; esac
              echo 1; exit 0
            fi
            exit 0 ;;
          logs) if [ -n "${FAKE_DOCKER_LOGS:-}" ]; then printf '%s\n' "$FAKE_DOCKER_LOGS" >&2; exit 0; fi; echo "line one"; echo "line two" >&2; echo "args: $*"; exit 0 ;;
        esac
        if [ "$1" = compose ]; then
          if [ -n "${FAKE_DOCKER_SLEEP_ON:-}" ]; then
            for a in "$@"; do
              if [ "$a" = "$FAKE_DOCKER_SLEEP_ON" ]; then
                # The trap before #sleeping: the test cancels on that line, so a signal must never find no trap.
                s=
                trap '[ -n "$s" ] && kill "$s" 2>/dev/null; echo cancelled > "$FAKE_DOCKER_CANCELLED"; exit 1' INT TERM HUP
                sleep 60 & s=$!
                echo "#sleeping" >&2
                wait "$s"
                exit 0
              fi
            done
          fi
          for a in "$@"; do
            if [ -n "${FAKE_DOCKER_FAIL:-}" ] && [ "$a" = "$FAKE_DOCKER_FAIL" ]; then echo "${FAKE_DOCKER_FAIL_MESSAGE:-boom: $a failed}" >&2; exit 3; fi
          done
          case "$*" in
            *"--dry-run"*) cat > /dev/null; echo " DRY-RUN MODE -  Container shop-web-1  Creating" >&2; echo " DRY-RUN MODE -  Container shop-web-1  Created" >&2 ;;
            "compose version --short") echo "2.30.0" ;;
            "compose version") echo "Docker Compose version v2.30.0" ;;
            *" config --services") cat > /dev/null; echo web; echo db ;;
            *" config --images") cat > /dev/null; echo nginx:1.27; echo postgres:17; echo nginx:1.27 ;;
            "compose ls --all --format json") printf '%s\n' "${FAKE_DOCKER_LS:-[]}" ;;
            *" ps --all --format json") echo '{"Service":"web","Name":"shop-web-1","Image":"nginx:1.27","State":"running","Health":"","Status":"Up 2 minutes","Publishers":[{"URL":"0.0.0.0","TargetPort":80,"PublishedPort":8080,"Protocol":"tcp"},{"URL":"","TargetPort":443,"PublishedPort":0,"Protocol":"tcp"}]}' ;;
            *) echo "ran: $*" ;;
          esac
          exit 0
        fi
        exit 0
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "timeops-docker-tests-" + Guid.NewGuid().ToString("N"));

    public LocalDockerHost()
    {
        Directory.CreateDirectory(Bin);
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(Temp);
        var docker = Path.Combine(Bin, "docker");
        File.WriteAllText(docker, FakeDocker.ReplaceLineEndings("\n") + "\n");
        File.SetUnixFileMode(docker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        // Never the machine's sudo: it could reach a real daemon.
        var sudo = Path.Combine(Bin, "sudo");
        File.WriteAllText(sudo, "#!/bin/sh\nexit 1\n");
        File.SetUnixFileMode(sudo, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public string Home => Path.Combine(_root, "home");

    private string Bin => Path.Combine(_root, "bin");

    public string LogPath => Path.Combine(_root, "docker.log");

    /// <summary>Where the fake writes <c>cancelled</c> when a sleeping compose command got a signal.</summary>
    public string CancelledPath => Path.Combine(_root, "cancelled");

    /// <summary>
    /// The host side's temp directory (<c>mktemp</c>): empty again after every run, cancelled ones included. GNU mktemp
    /// (Linux, CI) honours <c>TMPDIR</c>; macOS's ignores it, so there the emptiness checks prove nothing.
    /// </summary>
    public string Temp => Path.Combine(_root, "tmp");

    /// <summary>A cancelled command exited after TERM alone, within the grace period (its traps stopped docker).</summary>
    public bool ExitedAfterTerm { get; private set; }

    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(15);

    public Dictionary<string, string> Environment { get; } = new();

    public List<string> Commands { get; } = [];

    public List<string> Scripts { get; } = [];

    public IReadOnlyList<string> DockerCalls => File.Exists(LogPath) ? File.ReadAllLines(LogPath) : [];

    public string ProjectDirectory(string project) => Path.Combine(Home, ".timeops", "docker", project);

    public async Task<int> RunAsync(string command, string stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
    {
        Commands.Add(command);
        Scripts.Add(stdin);
        var start = new ProcessStartInfo("/bin/sh", ["-c", command])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // Only the fake bin and the system tools: no real docker or sudo.
        start.Environment["PATH"] = $"{Bin}:/usr/bin:/bin";
        start.Environment["HOME"] = Home;
        start.Environment["FAKE_DOCKER_LOG"] = LogPath;
        start.Environment["FAKE_DOCKER_CANCELLED"] = CancelledPath;
        start.Environment["TMPDIR"] = Temp;
        foreach (var (name, value) in Environment) start.Environment[name] = value;

        using var process = Process.Start(start)!;
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, false); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, true); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.StandardInput.WriteAsync(stdin);
        process.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            // As an SSH session: TERM to the command only (its children get nothing from us), a grace period, then the tree.
            await TerminateAsync(process);
            throw;
        }
        process.WaitForExit(); // flush the async readers
        return process.ExitCode;
    }

    private async Task TerminateAsync(Process process)
    {
        using (var kill = Process.Start(new ProcessStartInfo("kill", ["-TERM", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)])))
            if (kill is not null) await kill.WaitForExitAsync();
        using var grace = new CancellationTokenSource(Grace);
        try
        {
            await process.WaitForExitAsync(grace.Token);
            ExitedAfterTerm = true;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
