using System.Text;

namespace TimeOps.Docker;

/// <summary>
/// The fixed scripts of the engine. The command line is <see cref="Runner"/> (no value in it); the script arrives on
/// stdin into a private temp file and runs with stdin closed. Values are base64-encoded variable assignments at the top
/// of the script, so the remote shell never parses a value (.claude/rules/docker.md).
/// </summary>
internal static class DockerScripts
{
    /// <summary>
    /// The provisioning engine's runner, wrapped in <c>sh -c</c> so any login shell runs it the same, plus traps: the
    /// script file (it may carry secret values, base64) is removed on exit, also when the SSH session drops (HUP) or the
    /// run is stopped (INT, TERM).
    /// </summary>
    public const string Runner =
        "sh -c 'umask 077; f=$(mktemp) || exit 125; trap \"rm -f \\\"$f\\\"\" EXIT; trap \"exit 129\" HUP INT TERM; cat > \"$f\"; sh \"$f\" < /dev/null'";

    public const string ProjectVariable = "TIMEOPS_DOCKER_PROJECT";
    public const string ComposeVariable = "TIMEOPS_DOCKER_COMPOSE_B64";
    public const string WaitVariable = "TIMEOPS_DOCKER_WAIT";
    /// <summary>The env file of the run (secret values, <see cref="ComposeEnvFile"/>), base64 like the compose file.</summary>
    public const string EnvVariable = "TIMEOPS_DOCKER_ENV_B64";
    /// <summary>A container name or id (<see cref="ContainerRef"/>).</summary>
    public const string ContainerVariable = "TIMEOPS_DOCKER_CONTAINER";
    public const string TailVariable = "TIMEOPS_DOCKER_TAIL";
    /// <summary>Seconds; empty = from the start of the kept log.</summary>
    public const string SinceVariable = "TIMEOPS_DOCKER_SINCE";
    /// <summary><c>1</c> = prefix each line with its timestamp.</summary>
    public const string TimestampsVariable = "TIMEOPS_DOCKER_TIMESTAMPS";
    /// <summary>Bytes of log text read at most (+1 to tell a cut log from a full one).</summary>
    public const string MaxBytesVariable = "TIMEOPS_DOCKER_MAX_BYTES";

    public const int DockerMissingExit = 91;
    public const int NoDaemonAccessExit = 90;
    public const int ComposeMissingExit = 92;
    public const int WriteFailedExit = 94;
    public const int ContainerMissingExit = 93;

    /// <summary>
    /// The one command of the Docker API transport (spec 2026-12-05-docker-container-exec-design): the host's CLI relays
    /// its stdin / stdout to the daemon's unix socket (nothing listens on TCP). Same daemon access rule as the scripts;
    /// no docker = 91, no daemon access = 90. No value is ever part of it.
    /// </summary>
    public const string DialStdio =
        "sh -c 'command -v docker >/dev/null 2>&1 || exit 91; if docker info >/dev/null 2>&1; then exec docker system dial-stdio; " +
        "elif sudo -n docker info >/dev/null 2>&1; then exec sudo -n docker system dial-stdio; else exit 90; fi'";

    public const string DockerVersionKey = "docker_version";
    public const string ComposeVersionKey = "compose_version";
    public const string SudoKey = "sudo";
    public const string ServiceKey = "service";
    public const string ImageKey = "image";
    public const string ComposeFileKey = "timeops_file";

    /// <summary>
    /// Finds docker and how to reach the daemon (<c>$D</c>: <c>docker</c>, or <c>sudo -n docker</c> when the login user is
    /// not in the <c>docker</c> group).
    /// </summary>
    private const string Prelude = """
        command -v docker >/dev/null 2>&1 || exit 91
        if docker info >/dev/null 2>&1; then D="docker"; S=0
        elif sudo -n docker info >/dev/null 2>&1; then D="sudo -n docker"; S=1
        else exit 90; fi

        """;

    /// <summary>Compose scripts only: the compose plugin must be there (container scripts work without it).</summary>
    private const string ComposePrelude = """
        $D compose version >/dev/null 2>&1 || exit 92

        """;

    /// <summary>
    /// <c>"$@"</c> = the env files of every compose command: the project's own <c>.env</c> (passing <c>--env-file</c> turns
    /// off compose's default lookup) then TimeOps' file with the secret values.
    /// </summary>
    private const string ProjectPrelude = """
        DIR="$HOME/.timeops/docker/$TIMEOPS_DOCKER_PROJECT"
        P="$TIMEOPS_DOCKER_PROJECT"
        set --
        if [ -f "$DIR/.env" ]; then set -- "$@" --env-file "$DIR/.env"; fi

        """;

    /// <summary>The env file the last apply wrote (pull, up, down, ps).</summary>
    private const string StoredEnv = """
        if [ -f "$DIR/.timeops.env" ]; then set -- "$@" --env-file "$DIR/.timeops.env"; fi

        """;

    /// <summary>The run's own values in a private temp file, removed on exit (validate, dry run: nothing written in the project).</summary>
    private const string RunEnv = """
        if [ -n "${TIMEOPS_DOCKER_ENV_B64:-}" ]; then
          T=$(mktemp) || exit 94
          trap 'rm -f "$T"' EXIT
          printf '%s' "$TIMEOPS_DOCKER_ENV_B64" | base64 -d > "$T" || exit 94
          set -- "$@" --env-file "$T"
        fi

        """;

    public const string Check = """
        printf 'docker_version=%s\n' "$($D version --format '{{.Server.Version}}')"
        printf 'compose_version=%s\n' "$($D compose version --short)"
        printf 'sudo=%s\n' "$S"
        """;

    /// <summary>Services and images only: the resolved config may show values.</summary>
    public const string Validate = RunEnv + """
        SV=$(printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d | $D compose "$@" -p "$P" --project-directory "$DIR" -f - config --services) || exit $?
        IM=$(printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d | $D compose "$@" -p "$P" --project-directory "$DIR" -f - config --images) || exit $?
        printf '%s\n' "$SV" | sed 's/^/service=/'
        printf '%s\n' "$IM" | sed 's/^/image=/'
        """;

    /// <summary>
    /// What <c>up</c> would do to the running project, without doing it (<c>--dry-run</c>, Compose 2.18+): the file comes
    /// from stdin, nothing is written on the host. Compose prints its progress lines on stderr.
    /// </summary>
    public const string DryRun = RunEnv + """
        printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d | $D compose --dry-run "$@" -p "$P" --project-directory "$DIR" -f - up -d --remove-orphans
        """;

    /// <summary>The compose file TimeOps writes, then every project of the daemon (ownership check).</summary>
    public const string ListProjects = """
        printf 'timeops_file=%s\n' "$DIR/compose.yaml"
        $D compose ls --all --format json
        """;

    /// <summary>Private directory and file; written to a temp file, then renamed.</summary>
    /// <summary>
    /// Private directory and files, each written to a temp file then renamed: the compose file, and <c>.timeops.env</c>
    /// with the run's secret values (removed when the run has none).
    /// </summary>
    public const string Write = """
        mkdir -p "$DIR" || exit 94
        chmod 700 "$DIR" 2>/dev/null
        t=$(mktemp "$DIR/.compose.XXXXXX") || exit 94
        if ! { printf '%s' "$TIMEOPS_DOCKER_COMPOSE_B64" | base64 -d > "$t" && chmod 600 "$t" && mv -f "$t" "$DIR/compose.yaml"; }; then rm -f "$t"; exit 94; fi
        if [ -n "${TIMEOPS_DOCKER_ENV_B64:-}" ]; then
          e=$(mktemp "$DIR/.env.XXXXXX") || exit 94
          if ! { printf '%s' "$TIMEOPS_DOCKER_ENV_B64" | base64 -d > "$e" && chmod 600 "$e" && mv -f "$e" "$DIR/.timeops.env"; }; then rm -f "$e"; exit 94; fi
        else
          rm -f "$DIR/.timeops.env"
        fi
        exit 0
        """;

    public const string Pull = StoredEnv + """
        cd "$DIR" || exit 94
        $D compose "$@" -p "$P" -f compose.yaml pull --ignore-buildable
        """;

    public const string Up = StoredEnv + """
        cd "$DIR" || exit 94
        $D compose "$@" -p "$P" -f compose.yaml up -d --remove-orphans --wait --wait-timeout "$TIMEOPS_DOCKER_WAIT"
        """;

    /// <summary>Volumes and the project directory are kept (relative bind mounts hold data); the secret values file goes.</summary>
    public const string Down = StoredEnv + """
        if [ -f "$DIR/compose.yaml" ]; then
          cd "$DIR" && $D compose "$@" -p "$P" -f compose.yaml down --remove-orphans || exit $?
        else
          $D compose -p "$P" down --remove-orphans || exit $?
        fi
        rm -f "$DIR/.timeops.env"
        """;

    public const string Ps = StoredEnv + """
        $D compose "$@" -p "$P" ps --all --format json
        """;

    /// <summary>
    /// The last lines of one container's log, stdout and stderr merged as they came, cut to the last
    /// <c>$TIMEOPS_DOCKER_MAX_BYTES</c> bytes. A missing container exits 93.
    /// </summary>
    public const string ContainerLogs = """
        $D container inspect --format '{{.Id}}' "$TIMEOPS_DOCKER_CONTAINER" >/dev/null 2>&1 || exit 93
        set -- --tail "$TIMEOPS_DOCKER_TAIL"
        if [ -n "${TIMEOPS_DOCKER_SINCE:-}" ]; then set -- "$@" --since "${TIMEOPS_DOCKER_SINCE}s"; fi
        if [ "${TIMEOPS_DOCKER_TIMESTAMPS:-}" = 1 ]; then set -- "$@" --timestamps; fi
        $D logs "$@" "$TIMEOPS_DOCKER_CONTAINER" 2>&1 | tail -c "$TIMEOPS_DOCKER_MAX_BYTES"
        """;

    /// <summary>The whole script: variables, prelude, then <paramref name="body"/>.</summary>
    /// <param name="compose">The body runs compose (checks the plugin); false for container scripts.</param>
    public static string Build(string body, IReadOnlyDictionary<string, string> variables, bool project, bool compose = true)
    {
        var script = new StringBuilder();
        foreach (var (name, value) in variables)
        {
            // Base64 is [A-Za-z0-9+/=]: safe inside single quotes; decoded by the remote side, never parsed as shell.
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
            if (name is ComposeVariable or EnvVariable)
                script.Append(name).Append("='").Append(encoded).Append("'\n");
            else
                script.Append(name).Append("=\"$(printf '%s' '").Append(encoded).Append("' | base64 -d)\"\n");
        }
        script.Append(Prelude);
        if (compose) script.Append(ComposePrelude);
        if (project) script.Append(ProjectPrelude);
        script.Append(body.ReplaceLineEndings("\n")).Append('\n');
        return script.ToString();
    }
}
