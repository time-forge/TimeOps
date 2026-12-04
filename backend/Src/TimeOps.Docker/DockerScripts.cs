using System.Text;

namespace TimeOps.Docker;

/// <summary>
/// The fixed scripts of the engine. The command line is <see cref="Runner"/> (no value in it); the script arrives on
/// stdin into a private temp file and runs with stdin closed. Values are base64-encoded variable assignments at the top
/// of the script, so the remote shell never parses a value (.claude/rules/docker.md).
/// </summary>
internal static class DockerScripts
{
    /// <summary>Same runner as the provisioning engine: wrapped in <c>sh -c</c> so any login shell runs it the same.</summary>
    public const string Runner =
        "sh -c 'umask 077; f=$(mktemp) || exit 125; cat > \"$f\"; sh \"$f\" < /dev/null; rc=$?; rm -f \"$f\"; exit $rc'";

    public const string ProjectVariable = "TIMEOPS_DOCKER_PROJECT";
    public const string ComposeVariable = "TIMEOPS_DOCKER_COMPOSE_B64";
    public const string WaitVariable = "TIMEOPS_DOCKER_WAIT";

    public const int DockerMissingExit = 91;
    public const int NoDaemonAccessExit = 90;
    public const int ComposeMissingExit = 92;
    public const int WriteFailedExit = 94;

    public const string DockerVersionKey = "docker_version";
    public const string ComposeVersionKey = "compose_version";
    public const string SudoKey = "sudo";
    public const string ServiceKey = "service";
    public const string ImageKey = "image";
    public const string ComposeFileKey = "timeops_file";

    /// <summary>
    /// Finds docker and how to reach the daemon (<c>$D</c>: <c>docker</c>, or <c>sudo -n docker</c> when the login user is
    /// not in the <c>docker</c> group), and the compose plugin. The project directory is derived from the project name.
    /// </summary>
    private const string Prelude = """
        command -v docker >/dev/null 2>&1 || exit 91
        if docker info >/dev/null 2>&1; then D="docker"; S=0
        elif sudo -n docker info >/dev/null 2>&1; then D="sudo -n docker"; S=1
        else exit 90; fi
        $D compose version >/dev/null 2>&1 || exit 92

        """;

    private const string ProjectPrelude = """
        DIR="$HOME/.timeops/docker/$TIMEOPS_DOCKER_PROJECT"
        P="$TIMEOPS_DOCKER_PROJECT"

        """;

    public const string Check = """
        printf 'docker_version=%s\n' "$($D version --format '{{.Server.Version}}')"
        printf 'compose_version=%s\n' "$($D compose version --short)"
        printf 'sudo=%s\n' "$S"
        """;

    /// <summary>Services and images only: the resolved config may show values.</summary>
    public const string Validate = """
        SV=$(printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d | $D compose -p "$P" --project-directory "$DIR" -f - config --services) || exit $?
        IM=$(printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d | $D compose -p "$P" --project-directory "$DIR" -f - config --images) || exit $?
        printf '%s\n' "$SV" | sed 's/^/service=/'
        printf '%s\n' "$IM" | sed 's/^/image=/'
        """;

    /// <summary>
    /// What <c>up</c> would do to the running project, without doing it (<c>--dry-run</c>, Compose 2.18+): the file comes
    /// from stdin, nothing is written on the host. Compose prints its progress lines on stderr.
    /// </summary>
    public const string DryRun = """
        printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d | $D compose --dry-run -p "$P" --project-directory "$DIR" -f - up -d --remove-orphans
        """;

    /// <summary>The compose file TimeOps writes, then every project of the daemon (ownership check).</summary>
    public const string ListProjects = """
        printf 'timeops_file=%s\n' "$DIR/compose.yaml"
        $D compose ls --all --format json
        """;

    /// <summary>Private directory and file; written to a temp file, then renamed.</summary>
    public const string Write = """
        mkdir -p "$DIR" || exit 94
        chmod 700 "$DIR" 2>/dev/null
        t=$(mktemp "$DIR/.compose.XXXXXX") || exit 94
        if printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d > "$t" && chmod 600 "$t" && mv -f "$t" "$DIR/compose.yaml"; then exit 0; fi
        rm -f "$t"
        exit 94
        """;

    public const string Pull = """
        cd "$DIR" || exit 94
        $D compose -p "$P" -f compose.yaml pull --ignore-buildable
        """;

    public const string Up = """
        cd "$DIR" || exit 94
        $D compose -p "$P" -f compose.yaml up -d --remove-orphans --wait --wait-timeout "$TIMEOPS_DOCKER_WAIT"
        """;

    /// <summary>Volumes and the project directory are kept (relative bind mounts hold data).</summary>
    public const string Down = """
        if [ -f "$DIR/compose.yaml" ]; then
          cd "$DIR" && $D compose -p "$P" -f compose.yaml down --remove-orphans
        else
          $D compose -p "$P" down --remove-orphans
        fi
        """;

    public const string Ps = """
        $D compose -p "$P" ps --all --format json
        """;

    /// <summary>The whole script: variables, prelude, then <paramref name="body"/>.</summary>
    public static string Build(string body, IReadOnlyDictionary<string, string> variables, bool project)
    {
        var script = new StringBuilder();
        foreach (var (name, value) in variables)
        {
            // Base64 is [A-Za-z0-9+/=]: safe inside single quotes; decoded by the remote side, never parsed as shell.
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
            if (name == ComposeVariable)
                script.Append(name).Append("='").Append(encoded).Append("'\n");
            else
                script.Append(name).Append("=\"$(printf '%s' '").Append(encoded).Append("' | base64 -d)\"\n");
        }
        script.Append(Prelude);
        if (project) script.Append(ProjectPrelude);
        script.Append(body.ReplaceLineEndings("\n")).Append('\n');
        return script.ToString();
    }
}
