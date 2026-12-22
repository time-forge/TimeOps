namespace TimeOps.Builds.Tests.Support;

/// <summary>
/// A temp directory with a fake <c>docker</c> (and <c>sudo</c>) first on the <c>PATH</c>, for running the engine's scripts
/// in a local <c>sh</c>. The fake records each <c>buildx build</c> argument on its own line, stores the context it reads
/// from stdin and copies every <c>--secret src=</c> file; <c>image inspect</c> answers the built image's id and
/// <c>push</c> copies its config dir's <c>config.json</c> and prints a digest. <c>image ls</c> lists the first column of
/// the file <c>images</c> (<c>reference created</c> per line), <c>image inspect --format {{.Created}}</c> answers its second;
/// <c>rmi</c> refuses the references in <c>in-use</c> and appends the others to <c>removed</c>. Through sudo it acts as root would: a
/// <c>--config</c> or <c>--iidfile</c> given to buildx leaves something the login user can neither read nor remove.
/// </summary>
internal sealed class FakeDockerHost : IDisposable
{
    public const string ImageId = "sha256:0123456789abcdef";
    public const string PushedDigest = "sha256:feedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeef";

    /// <summary>
    /// <c>FAKE_NEEDS_SUDO=1</c>: docker works only through sudo; <c>FAKE_NO_BUILDX=1</c>: no buildx plugin;
    /// <c>FAKE_BUILD_FAIL=1</c>: the build prints buildx-like errors and exits 1 (the first line repeats
    /// <c>FAKE_BUILD_ECHO</c>); <c>FAKE_BUILD_SLEEP</c>: seconds to sleep before building; <c>FAKE_PUSH_FAIL=1</c>: push is denied.
    /// </summary>
    private const string FakeDocker = """
        #!/bin/sh
        if [ "${FAKE_NEEDS_SUDO:-0}" = 1 ] && [ "${FAKE_VIA_SUDO:-0}" != 1 ]; then exit 1; fi
        echo "$*" >> "$FAKE_ROOT/calls"
        [ "$FAKE_VIA_SUDO" = 1 ] && echo sudo >> "$FAKE_ROOT/calls"
        cfg=""
        if [ "$1" = --config ]; then cfg="$2"; shift 2; fi
        if [ "$1" = -H ]; then printf '%s' "$2" > "$FAKE_ROOT/host"; shift 2; fi
        case "$1" in
          info) exit 0 ;;
          version) echo "27.5.1"; exit 0 ;;
          context) echo "${FAKE_DOCKER_HOST:-unix:///run/fake-docker.sock}"; exit 0 ;;
          image)
            case "$2" in
              ls) [ -f "$FAKE_ROOT/images" ] && cut -d' ' -f1 "$FAKE_ROOT/images"; exit 0 ;;
              inspect)
                if [ "$4" = '{{.Created}}' ]; then
                  line=$(grep -F "$5 " "$FAKE_ROOT/images" | head -n 1); [ -n "$line" ] || exit 1; echo "${line#* }"; exit 0
                fi
                [ -f "$FAKE_ROOT/built" ] || exit 1; cat "$FAKE_ROOT/built"; exit 0 ;;
            esac
            exit 0 ;;
          rmi)
            if grep -qxF "$2" "$FAKE_ROOT/in-use" 2>/dev/null; then
              echo "Error response from daemon: conflict: unable to remove repository reference \"$2\" (must force) - container 0a1b is using its referenced image" >&2; exit 1
            fi
            echo "$2" >> "$FAKE_ROOT/removed"; echo "Untagged: $2"; exit 0 ;;
          push)
            [ -n "$cfg" ] && cp "$cfg/config.json" "$FAKE_ROOT/config.json"
            [ -n "$cfg" ] && [ -L "$cfg/cli-plugins" ] && echo linked > "$FAKE_ROOT/plugins"
            echo "The push refers to repository [$2]"
            if [ "${FAKE_PUSH_FAIL:-0}" = 1 ]; then echo "denied: requested access to the resource is denied" >&2; exit 1; fi
            printf '%s\n' "$2" > "$FAKE_ROOT/pushed"
            echo "1: digest: sha256:feedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeeffeedbeef size: 1234"
            exit 0 ;;
          buildx)
            if [ "$2" != build ]; then [ "${FAKE_NO_BUILDX:-0}" = 1 ] && exit 1; echo "github.com/docker/buildx v0.20.1 fake"; exit 0; fi ;;
          *) exit 0 ;;
        esac
        # buildx build. As root (sudo), state it keeps under --config is a directory the login user cannot empty.
        if [ "$FAKE_VIA_SUDO" = 1 ] && [ -n "$cfg" ]; then mkdir -p "$cfg/buildx/refs" && echo x > "$cfg/buildx/refs/x" && chmod 500 "$cfg/buildx/refs"; fi
        : > "$FAKE_ROOT/args"
        prev=""; iid=""
        for a in "$@"; do
          printf '%s\n' "$a" >> "$FAKE_ROOT/args"
          case "$prev" in
            --iidfile) iid="$a" ;;
            --secret)
              id=$(printf '%s' "$a" | sed 's/^id=\([^,]*\),src=.*/\1/')
              src=$(printf '%s' "$a" | sed 's/^id=[^,]*,src=//')
              cp "$src" "$FAKE_ROOT/secret-$id" ;;
          esac
          prev="$a"
        done
        cat > "$FAKE_ROOT/context.tar.gz"
        if [ -n "${FAKE_BUILD_SLEEP:-}" ]; then
          sleep "$FAKE_BUILD_SLEEP" & s=$!
          trap 'kill "$s" 2>/dev/null; echo cancelled > "$FAKE_ROOT/cancelled"; exit 1' INT TERM HUP
          # Only now: a test cancels when it reads this line, and the trap must already be set.
          echo "#3 sleeping" >&2
          wait "$s"
        fi
        echo "#1 [internal] load build definition from Dockerfile" >&2
        if [ "${FAKE_BUILD_FAIL:-0}" = 1 ]; then
          echo "#5 ${FAKE_BUILD_ECHO:-}" >&2
          echo "ERROR: failed to solve: process \"/bin/sh -c exit 3\" did not complete successfully: exit code: 3 ${FAKE_BUILD_ECHO:-}" >&2
          echo "View build details: fake://build" >&2
          exit 1
        fi
        echo "#9 DONE 0.1s" >&2
        printf 'sha256:0123456789abcdef' > "$FAKE_ROOT/built"
        if [ -n "$iid" ]; then printf 'sha256:0123456789abcdef' > "$iid"; [ "$FAKE_VIA_SUDO" = 1 ] && chmod 000 "$iid"; fi
        exit 0
        """;

    private const string FakeSudo = """
        #!/bin/sh
        [ "${FAKE_SUDO_OK:-0}" = 1 ] || exit 1
        [ "$1" = -n ] && shift
        FAKE_VIA_SUDO=1 exec "$@"
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "timeops-builds-tests-" + Guid.NewGuid().ToString("N"));

    public FakeDockerHost(bool withDocker = true)
    {
        Directory.CreateDirectory(Bin);
        Directory.CreateDirectory(Home);
        if (withDocker) WriteExecutable("docker", FakeDocker);
        WriteExecutable("sudo", FakeSudo);
        // No system directory on the PATH: a real docker (CI runners have one) must never answer for the fake or its absence.
        LinkTools();
        Environment["PATH"] = $"{Bin}:{Tools}";
        Environment["HOME"] = Home;
        Environment["FAKE_ROOT"] = _root;
        Environment["TMPDIR"] = Temp;
        Directory.CreateDirectory(Temp);
    }

    public Dictionary<string, string> Environment { get; } = new();

    public string Home => Path.Combine(_root, "home");

    /// <summary>The host side's temp directory (<c>mktemp</c>): empty again after every run.</summary>
    public string Temp => Path.Combine(_root, "tmp");

    private string Bin => Path.Combine(_root, "bin");

    private string Tools => Path.Combine(_root, "tools");

    /// <summary>Every command the scripts and the fakes use, except docker and sudo.</summary>
    private static readonly string[] ToolNames =
    [
        "sh", "mktemp", "rm", "dd", "cat", "base64", "mkdir", "ln", "tail", "head", "tr", "sed", "cp", "cut", "grep", "chmod", "sleep",
        "kill", "printf", "echo", "env", "ls", "true", "false", "test", "[",
    ];

    private static readonly string[] SystemDirectories = ["/usr/bin", "/bin", "/usr/sbin", "/sbin"];

    private void LinkTools()
    {
        Directory.CreateDirectory(Tools);
        foreach (var tool in ToolNames)
        {
            var found = SystemDirectories.Select(d => Path.Combine(d, tool)).FirstOrDefault(File.Exists);
            if (found is not null) File.CreateSymbolicLink(Path.Combine(Tools, tool), found);
        }
    }

    public LocalBuildShell CreateShell() => new(Environment);

    public IReadOnlyList<string> Args => ReadLines("args");

    public IReadOnlyList<string> Calls => ReadLines("calls");

    public void WriteFile(string name, string content) => File.WriteAllText(Path.Combine(_root, name), content);

    public string? ReadFile(string name) => File.Exists(Path.Combine(_root, name)) ? File.ReadAllText(Path.Combine(_root, name)) : null;

    public string ContextArchivePath => Path.Combine(_root, "context.tar.gz");

    private IReadOnlyList<string> ReadLines(string name) => File.Exists(Path.Combine(_root, name)) ? File.ReadAllLines(Path.Combine(_root, name)) : [];

    private void WriteExecutable(string name, string content)
    {
        var path = Path.Combine(Bin, name);
        File.WriteAllText(path, content.ReplaceLineEndings("\n") + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose()
    {
        try
        {
            // Give back what the fake root left unwritable, so the test's own cleanup can remove it.
            foreach (var dir in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories))
                File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
