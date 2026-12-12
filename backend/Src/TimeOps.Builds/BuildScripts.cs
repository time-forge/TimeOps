using System.Text;

namespace TimeOps.Builds;

/// <summary>
/// The fixed scripts of the engine (spec "How a build runs"). The command line is <see cref="Runner"/> (no value in it);
/// stdin is <c>&lt;script length&gt;\n&lt;script&gt;&lt;context tar.gz&gt;</c>. Values are base64 variable assignments at the top of
/// the script, so the remote shell never parses a value; lists are one base64 variable with a line <c>NAME base64(value)</c>
/// per entry, decoded by the script into argv (build args) or private files (secrets).
/// </summary>
internal static class BuildScripts
{
    /// <summary>
    /// Starts with <c>exec</c>: sshd runs the command in the login shell, and dash (unlike bash) does not replace itself with
    /// the last command of <c>-c</c>, so a signal would reach only that outer shell and the build would go on. Then reads
    /// the script length, copies exactly that many bytes (<c>dd bs=1</c> never reads ahead) into a private temp file and
    /// <c>exec</c>s it with the file's path as <c>$1</c> (the script deletes it first): a signal sent to the command (SSH
    /// <c>signal</c> request) reaches the script itself, whose traps stop docker and clean up. The rest of stdin stays for
    /// <c>docker buildx build -</c>.
    /// </summary>
    public const string Runner =
        "exec sh -c 'umask 077; f=$(mktemp) || exit 125; trap \"rm -f \\\"$f\\\"\" EXIT; trap \"exit 129\" HUP INT TERM; " +
        "IFS= read -r n || exit 126; case \"$n\" in \"\"|*[!0-9]*) exit 126;; esac; " +
        "dd bs=1 count=\"$n\" of=\"$f\" 2>/dev/null || exit 126; trap - EXIT HUP INT TERM; exec sh \"$f\" \"$f\"'";

    public const string TagVariable = "TIMEOPS_BUILD_TAG";
    public const string DockerfileVariable = "TIMEOPS_BUILD_DOCKERFILE";
    public const string TargetVariable = "TIMEOPS_BUILD_TARGET";
    public const string PlatformVariable = "TIMEOPS_BUILD_PLATFORM";
    public const string OutputVariable = "TIMEOPS_BUILD_OUTPUT";
    public const string NoCacheVariable = "TIMEOPS_BUILD_NO_CACHE";
    public const string PullVariable = "TIMEOPS_BUILD_PULL";

    /// <summary>Lines <c>NAME base64(value)</c>, the whole list base64 again.</summary>
    public const string ArgsVariable = "TIMEOPS_BUILD_ARGS_B64";

    /// <summary>Lines <c>ID base64(value)</c>, the whole list base64 again; each value becomes a private file.</summary>
    public const string SecretsVariable = "TIMEOPS_BUILD_SECRETS_B64";

    /// <summary><see cref="List"/> of the image labels (<c>key base64(value)</c> per line).</summary>
    public const string LabelsVariable = "TIMEOPS_BUILD_LABELS_B64";

    /// <summary>The Docker <c>config.json</c> with the registry login (push), base64.</summary>
    public const string AuthVariable = "TIMEOPS_BUILD_AUTH_B64";

    public const string OutputPush = "push";
    public const string OutputLoad = "load";
    public const string Enabled = "1";
    public const char ListSeparator = ' ';
    public const char LineEnd = '\n';

    public const int NoDaemonAccessExit = 90;
    public const int DockerMissingExit = 91;
    public const int BuildxMissingExit = 97;
    public const int WorkDirectoryExit = 98;
    public const int RunnerTempExit = 125;
    public const int RunnerInputExit = 126;
    public const int HangupExit = 129;
    public const int InterruptExit = 130;
    public const int TerminateExit = 143;

    public const string DockerVersionKey = "docker_version";
    public const string BuildxVersionKey = "buildx_version";
    public const string SudoKey = "sudo";
    public const string ImageIdKey = "timeops_iid";
    public const char KeySeparator = '=';

    /// <summary>
    /// Finds docker and how to reach the daemon (<c>$D</c>: <c>docker</c>, or <c>sudo -n docker</c>), then buildx. Nothing
    /// here reads stdin: the context that follows the script is for docker only.
    /// </summary>
    private const string Prelude = """
        if [ -n "${1:-}" ]; then rm -f "$1"; fi
        set --
        command -v docker >/dev/null 2>&1 || exit 91
        if docker info >/dev/null 2>&1 </dev/null; then D="docker"; S=0
        elif sudo -n docker info >/dev/null 2>&1 </dev/null; then D="sudo -n docker"; S=1
        else exit 90; fi
        $D buildx version >/dev/null 2>&1 </dev/null || exit 97

        """;

    public const string Check = """
        printf 'docker_version=%s\n' "$($D version --format '{{.Server.Version}}' </dev/null)"
        printf 'buildx_version=%s\n' "$($D buildx version </dev/null)"
        printf 'sudo=%s\n' "$S"
        """;

    /// <summary>
    /// A private work directory (removed on exit) holds the decoded lists and one file per secret (<c>--secret src=</c>:
    /// files work through sudo, which drops the environment). docker writes **nothing** into it: through <c>sudo -n docker</c>
    /// it runs as root, and a file root writes there could not be read or removed by the login user. So the build loads
    /// the image (<c>--load</c>, no <c>--iidfile</c>, no <c>--config</c>: buildx keeps its state in the daemon user's own
    /// config) and its id comes from <c>image inspect</c>. A push is a second step, <c>docker push</c> with a config dir of
    /// its own holding only the login (push only reads it); that config loses the current Docker context, so its endpoint
    /// is read first and passed as <c>-H</c>. The context is stdin (<c>-</c>, through fd 3: a background command's stdin is
    /// /dev/null otherwise). docker runs in the background and the script <c>wait</c>s, so INT / TERM / HUP run the traps
    /// at once (a shell defers traps while a foreground child runs): the signal is passed on to docker (sudo relays it),
    /// then the work dir with the secrets is removed.
    /// </summary>
    public const string Build = """
        W=$(mktemp -d) || exit 98
        P=""
        trap 'rm -rf "$W"' EXIT
        trap 'if [ -n "$P" ]; then kill -INT "$P" 2>/dev/null; wait "$P"; fi; exit 130' INT
        trap 'if [ -n "$P" ]; then kill -TERM "$P" 2>/dev/null; wait "$P"; fi; exit 143' TERM
        trap 'if [ -n "$P" ]; then kill -HUP "$P" 2>/dev/null; wait "$P"; fi; exit 129' HUP
        set -- buildx build --progress=plain -f "$TIMEOPS_BUILD_DOCKERFILE" -t "$TIMEOPS_BUILD_TAG"
        if [ -n "$TIMEOPS_BUILD_TARGET" ]; then set -- "$@" --target "$TIMEOPS_BUILD_TARGET"; fi
        if [ -n "$TIMEOPS_BUILD_PLATFORM" ]; then set -- "$@" --platform "$TIMEOPS_BUILD_PLATFORM"; fi
        if [ -n "${TIMEOPS_BUILD_ARGS_B64:-}" ]; then
          printf '%s' "$TIMEOPS_BUILD_ARGS_B64" | base64 -d > "$W/args" || exit 98
          while read -r n v; do
            set -- "$@" --build-arg "$n=$(printf '%s' "$v" | base64 -d)"
          done < "$W/args"
        fi
        if [ -n "${TIMEOPS_BUILD_LABELS_B64:-}" ]; then
          printf '%s' "$TIMEOPS_BUILD_LABELS_B64" | base64 -d > "$W/labels" || exit 98
          while read -r n v; do
            set -- "$@" --label "$n=$(printf '%s' "$v" | base64 -d)"
          done < "$W/labels"
        fi
        i=0
        if [ -n "${TIMEOPS_BUILD_SECRETS_B64:-}" ]; then
          printf '%s' "$TIMEOPS_BUILD_SECRETS_B64" | base64 -d > "$W/secrets" || exit 98
          while read -r n v; do
            i=$((i + 1))
            printf '%s' "$v" | base64 -d > "$W/secret-$i" || exit 98
            set -- "$@" --secret "id=$n,src=$W/secret-$i"
          done < "$W/secrets"
        fi
        if [ "$TIMEOPS_BUILD_NO_CACHE" = 1 ]; then set -- "$@" --no-cache; fi
        if [ "$TIMEOPS_BUILD_PULL" = 1 ]; then set -- "$@" --pull; fi
        exec 3<&0
        $D "$@" --load - <&3 &
        P=$!; wait "$P"; rc=$?; P=""
        exec 3<&-
        if [ "$rc" != 0 ]; then exit "$rc"; fi
        printf 'timeops_iid=%s\n' "$($D image inspect --format '{{.Id}}' "$TIMEOPS_BUILD_TAG" </dev/null)"
        if [ "$TIMEOPS_BUILD_OUTPUT" = push ]; then
          mkdir "$W/config" || exit 98
          if [ -n "${TIMEOPS_BUILD_AUTH_B64:-}" ]; then
            printf '%s' "$TIMEOPS_BUILD_AUTH_B64" | base64 -d > "$W/config/config.json" || exit 98
          else
            printf '{}' > "$W/config/config.json" || exit 98
          fi
          H=$($D context inspect --format '{{.Endpoints.docker.Host}}' 2>/dev/null </dev/null) || H=""
          set -- --config "$W/config"
          if [ -n "$H" ]; then set -- "$@" -H "$H"; fi
          $D "$@" push "$TIMEOPS_BUILD_TAG" </dev/null &
          P=$!; wait "$P"; rc=$?; P=""
          if [ "$rc" != 0 ]; then exit "$rc"; fi
        fi
        """;

    /// <summary>Label filters of <see cref="ListImages"/> (<c>key</c> or <c>key=value</c>), one per line.</summary>
    public const string ImageLabelsVariable = "TIMEOPS_IMAGES_LABELS_B64";
    public const string ImageRepositoryVariable = "TIMEOPS_IMAGES_REPOSITORY";

    /// <summary>References <see cref="RemoveImages"/> removes, one per line.</summary>
    public const string RemoveVariable = "TIMEOPS_IMAGES_REMOVE_B64";

    public const string ImageKey = "timeops_image";
    public const string RemovedKey = "timeops_removed";
    public const string KeptKey = "timeops_kept";

    /// <summary>
    /// Tagged images of one repository carrying every label filter: one <c>timeops_image=&lt;created&gt; &lt;reference&gt;</c>
    /// line each (<c>created</c> RFC 3339 from <c>image inspect</c>). Filters and references are validated tokens without
    /// spaces or glob characters, so they are split by the shell as words (with globbing off).
    /// </summary>
    public const string ListImages = """
        set -f
        F=$(printf '%s' "$TIMEOPS_IMAGES_LABELS_B64" | base64 -d)
        set --
        for f in $F; do set -- "$@" --filter "label=$f"; done
        L=$($D image ls "$@" --filter "reference=$TIMEOPS_IMAGES_REPOSITORY" --format '{{.Repository}}:{{.Tag}}' </dev/null) || exit 1
        printf '%s\n' "$L" | while read -r ref; do
          case "$ref" in ''|*:'<none>') continue ;; esac
          c=$($D image inspect --format '{{.Created}}' "$ref" </dev/null) || continue
          printf 'timeops_image=%s %s\n' "$c" "$ref"
        done
        """;

    /// <summary>
    /// <c>docker rmi</c> each reference (no <c>-f</c>: an image a container uses, running or stopped, is refused and kept).
    /// One <c>timeops_removed=&lt;reference&gt;</c> or <c>timeops_kept=&lt;reference&gt; &lt;docker's reason&gt;</c> line each.
    /// </summary>
    public const string RemoveImages = """
        set -f
        R=$(printf '%s' "$TIMEOPS_IMAGES_REMOVE_B64" | base64 -d)
        for r in $R; do
          if out=$($D rmi "$r" </dev/null 2>&1); then
            printf 'timeops_removed=%s\n' "$r"
          else
            printf 'timeops_kept=%s %s\n' "$r" "$(printf '%s' "$out" | tail -n 1)"
          fi
        done
        """;

    /// <summary>Variables kept base64 in the script (decoded where used): lists and the registry config.</summary>
    private static readonly HashSet<string> RawVariables = [ArgsVariable, SecretsVariable, LabelsVariable, AuthVariable, ImageLabelsVariable, RemoveVariable];

    public static string Compose(string body, IReadOnlyDictionary<string, string> variables)
    {
        var script = new StringBuilder();
        foreach (var (name, value) in variables)
        {
            // Base64 is [A-Za-z0-9+/=]: safe inside single quotes; decoded by the remote side, never parsed as shell.
            var encoded = Base64(value);
            if (RawVariables.Contains(name))
                script.Append(name).Append("='").Append(encoded).Append("'\n");
            else
                script.Append(name).Append("=\"$(printf '%s' '").Append(encoded).Append("' | base64 -d)\"\n");
        }
        script.Append(Prelude);
        script.Append(body.ReplaceLineEndings("\n")).Append('\n');
        return script.ToString();
    }

    /// <summary>One line <c>NAME base64(value)</c> per entry (names validated: no space, no line break).</summary>
    public static string List(IReadOnlyDictionary<string, string> entries)
    {
        var list = new StringBuilder();
        foreach (var (name, value) in entries) list.Append(name).Append(ListSeparator).Append(Base64(value)).Append(LineEnd);
        return list.ToString();
    }

    /// <summary>The stdin of <see cref="Runner"/> before the context: the script's byte length, a newline, the script.</summary>
    public static byte[] Header(string script)
    {
        var bytes = Encoding.UTF8.GetBytes(script);
        var length = Encoding.ASCII.GetBytes(bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + LineEnd);
        return [.. length, .. bytes];
    }

    private static string Base64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
