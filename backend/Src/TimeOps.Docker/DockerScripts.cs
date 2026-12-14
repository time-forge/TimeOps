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
    /// The script arrives on stdin into a private temp file (it may carry secret values, base64), removed by traps until the
    /// script runs; then the script is <c>exec</c>ed with its path as <c>$1</c> and removes it first (<see cref="Prelude"/>).
    /// Both shells are <c>exec</c>ed: sshd runs the command in the login shell, and dash (Debian's <c>/bin/sh</c>), unlike
    /// bash, does not replace itself with the last command of <c>-c</c>; a stop signal (SSH <c>signal</c> request) must
    /// reach the script itself, whose traps pass it on to the docker command running (<c>timeops_run</c>).
    /// </summary>
    public const string Runner =
        "exec sh -c 'umask 077; f=$(mktemp) || exit 125; trap \"rm -f \\\"$f\\\"\" EXIT; trap \"exit 129\" HUP INT TERM; cat > \"$f\"; " +
        "trap - EXIT HUP INT TERM; exec sh \"$f\" \"$f\" < /dev/null'";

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

    /// <summary>A file name in the proxy's dynamic directory (validated by the client).</summary>
    public const string FileVariable = "TIMEOPS_DOCKER_FILE";
    /// <summary>A route file's content, base64 like the compose file.</summary>
    public const string ContentVariable = "TIMEOPS_DOCKER_CONTENT_B64";
    /// <summary>Space-separated port numbers (validated integers).</summary>
    public const string PortsVariable = "TIMEOPS_DOCKER_PORTS";
    /// <summary>A hostname searched in the proxy's log (matched as a fixed string, never as a pattern).</summary>
    public const string HostnameVariable = "TIMEOPS_DOCKER_HOSTNAME";

    public const int DockerMissingExit = 91;
    public const int NoDaemonAccessExit = 90;
    public const int ComposeMissingExit = 92;
    public const int WriteFailedExit = 94;
    public const int ContainerMissingExit = 93;
    /// <summary>The proxy's <c>dynamic/</c> directory is not writable (Docker created it as root) and <c>sudo -n</c> could not fix it.</summary>
    public const int ProxyDirectoryExit = 95;
    /// <summary>The proxy's <c>acme/acme.json</c> could not be moved aside (root-owned and no <c>sudo -n</c>).</summary>
    public const int ProxyAcmeExit = 96;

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
    public const string Ipv4Key = "ipv4";
    public const string Ipv6Key = "ipv6";
    public const string UsedKey = "used";
    public const string FileKey = "file";

    /// <summary>
    /// Removes the script's own file (<c>$1</c>, from <see cref="Runner"/>). Then the stop traps: a long docker command runs
    /// through <c>timeops_run</c>, in the background with the script <c>wait</c>ing (a shell runs a trap only once its
    /// foreground command ends, but at once during <c>wait</c>), so INT / TERM / HUP is passed on to it (sudo relays it)
    /// and the script exits once it stopped. Then finds docker and how to reach the daemon (<c>$D</c>: <c>docker</c>, or
    /// <c>sudo -n docker</c> when the login user is not in the <c>docker</c> group).
    /// </summary>
    private const string Prelude = """
        if [ -n "${1:-}" ]; then rm -f "$1"; fi
        set --
        CHILD=""
        trap 'if [ -n "$CHILD" ]; then kill -TERM "$CHILD" 2>/dev/null; wait "$CHILD"; fi; exit 143' TERM
        trap 'if [ -n "$CHILD" ]; then kill -INT "$CHILD" 2>/dev/null; wait "$CHILD"; fi; exit 130' INT
        trap 'if [ -n "$CHILD" ]; then kill -HUP "$CHILD" 2>/dev/null; wait "$CHILD"; fi; exit 129' HUP
        timeops_run() { "$@" </dev/null & CHILD=$!; wait "$CHILD"; rc=$?; CHILD=""; return "$rc"; }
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

    /// <summary>
    /// Pulls every image, but a pull failure is not the end: an image only on this host (built here, or loaded) cannot be
    /// pulled, and compose's own <c>up</c> uses it. So failures are ignored, then every image of the file must be on the
    /// host: a missing one fails with its name (compose's pull error is in the log above). An image with no registry digest
    /// was never pulled (built or loaded on the host): a line says it is used as it is.
    /// </summary>
    public const string Pull = StoredEnv + """
        cd "$DIR" || exit 94
        timeops_run $D compose "$@" -p "$P" -f compose.yaml pull --ignore-buildable --ignore-pull-failures || exit $?
        IMAGES=$($D compose "$@" -p "$P" -f compose.yaml config --images) || exit $?
        set -f
        MISSING=""
        for i in $IMAGES; do
          if n=$($D image inspect --format '{{len .RepoDigests}}' "$i" 2>/dev/null); then
            if [ "$n" = 0 ]; then printf 'Image %s is on this host only (not on a registry): using it.\n' "$i"; fi
          else
            MISSING="$MISSING $i"
          fi
        done
        if [ -n "$MISSING" ]; then
          printf 'Image(s) neither pulled nor on the host:%s (see the pull error above).\n' "$MISSING" >&2
          exit 1
        fi
        """;

    public const string Up = StoredEnv + """
        cd "$DIR" || exit 94
        timeops_run $D compose "$@" -p "$P" -f compose.yaml up -d --remove-orphans --wait --wait-timeout "$TIMEOPS_DOCKER_WAIT"
        """;

    /// <summary>Volumes and the project directory are kept (relative bind mounts hold data); the secret values file goes.</summary>
    public const string Down = StoredEnv + """
        if [ -f "$DIR/compose.yaml" ]; then
          cd "$DIR" && timeops_run $D compose "$@" -p "$P" -f compose.yaml down --remove-orphans || exit $?
        else
          timeops_run $D compose -p "$P" down --remove-orphans || exit $?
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

    /// <summary>
    /// The host's public addresses as seen from the Internet: a fixed echo service over IPv4 then IPv6 (curl, else wget),
    /// 5 s each; an empty value = none (no route, no tool). The client checks each is an address of its family.
    /// </summary>
    public const string PublicAddresses = """
        get() { if command -v curl >/dev/null 2>&1; then curl -"$1" -fsS --max-time 5 "$2" 2>/dev/null; elif command -v wget >/dev/null 2>&1; then wget -"$1" -qO- -T 5 "$2" 2>/dev/null; fi; }
        printf 'ipv4=%s\n' "$(get 4 https://api.ipify.org | head -c 64)"
        printf 'ipv6=%s\n' "$(get 6 https://api6.ipify.org | head -c 64)"
        exit 0
        """;

    /// <summary>
    /// Who holds each port: a container publishing it (<c>docker ps --filter publish</c>), else a listening process
    /// (<c>ss</c>, else <c>netstat</c>; the name only when the login user may see it). One <c>used=</c> line per taken port.
    /// </summary>
    public const string PortUsers = """
        for p in $TIMEOPS_DOCKER_PORTS; do
          c=$($D ps --filter "publish=$p" --format '{{.Names}}' 2>/dev/null | head -n 1)
          if [ -n "$c" ]; then printf 'used=%s container %s\n' "$p" "$c"; continue; fi
          l=""
          if command -v ss >/dev/null 2>&1; then l=$(ss -ltnpH "sport = :$p" 2>/dev/null | head -n 1)
          elif command -v netstat >/dev/null 2>&1; then l=$(netstat -ltnp 2>/dev/null | awk -v p=":$p" '$4 ~ p"$"' | head -n 1); fi
          if [ -n "$l" ]; then n=$(printf '%s' "$l" | sed -n 's/.*users:(("\([^"]*\)".*/\1/p'); printf 'used=%s process %s\n' "$p" "${n:-unknown}"; fi
        done
        exit 0
        """;

    /// <summary>A file in the project's <c>dynamic/</c> directory (the proxy's routes): private, temp file then rename (the proxy watches the directory).</summary>
    /// <remarks>
    /// A <c>dynamic/</c> that compose created (a bind mount source missing at <c>up</c>) belongs to root: the script
    /// takes it back with <c>sudo -n chown</c> when it can, else exits <see cref="ProxyDirectoryExit"/>.
    /// </remarks>
    public const string WriteProxyFile = ProxyDirectoryPrelude + """
        chmod 700 "$DIR" "$DIR/dynamic" 2>/dev/null
        t=$(mktemp "$DIR/dynamic/.route.XXXXXX") || exit 95
        if ! { printf '%s' "$TIMEOPS_DOCKER_CONTENT_B64" | base64 -d > "$t" && chmod 600 "$t" && mv -f "$t" "$DIR/dynamic/$TIMEOPS_DOCKER_FILE"; }; then rm -f "$t"; exit 95; fi
        exit 0
        """;

    public const string RemoveProxyFile = """
        [ -e "$DIR/dynamic/$TIMEOPS_DOCKER_FILE" ] || exit 0

        """ + ProxyDirectoryPrelude + """
        rm -f "$DIR/dynamic/$TIMEOPS_DOCKER_FILE" || exit 95
        exit 0
        """;

    private const string ProxyDirectoryPrelude = """
        mkdir -p "$DIR/dynamic" || exit 95
        if [ ! -w "$DIR/dynamic" ]; then sudo -n chown "$(id -u):$(id -g)" "$DIR/dynamic" 2>/dev/null || exit 95; [ -w "$DIR/dynamic" ] || exit 95; fi

        """;

    /// <summary>
    /// The proxy's last log line (within <c>$TIMEOPS_DOCKER_SINCE</c> seconds) that names the hostname and is about a
    /// certificate: the CA's reason when an order failed. Empty output = none. Proxy logs hold no keys.
    /// </summary>
    public const string ProxyAcmeError = """
        $D container inspect --format '{{.Id}}' "$TIMEOPS_DOCKER_CONTAINER" >/dev/null 2>&1 || exit 93
        $D logs --since "${TIMEOPS_DOCKER_SINCE}s" "$TIMEOPS_DOCKER_CONTAINER" 2>&1 | grep -F -- "$TIMEOPS_DOCKER_HOSTNAME" | grep -i -e acme -e certificate | tail -n 1 | head -c 1000
        exit 0
        """;

    /// <summary>
    /// Moves the proxy's ACME store aside (<c>acme/acme.json</c> → <c>acme/acme-&lt;UTC&gt;.json.bak</c>, kept) so the next
    /// start requests every certificate again (spec 2026-12-06-certificates-design "C1b"). The file holds private keys: it
    /// is moved on the host, never read. No file = nothing to do; not movable = exit 96.
    /// </summary>
    public const string BackupProxyAcme = """
        [ -e "$DIR/acme/acme.json" ] || exit 0
        b="$DIR/acme/acme-$(date -u +%Y%m%dT%H%M%SZ).json.bak"
        mv "$DIR/acme/acme.json" "$b" 2>/dev/null || sudo -n mv "$DIR/acme/acme.json" "$b" 2>/dev/null || exit 96
        exit 0
        """;

    public const string ListProxyFiles = """
        for f in "$DIR/dynamic"/*.yaml; do [ -f "$f" ] && printf 'file=%s\n' "${f##*/}"; done
        exit 0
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
            if (name is ComposeVariable or EnvVariable or ContentVariable)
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
