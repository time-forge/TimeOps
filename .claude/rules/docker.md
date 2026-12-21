---
paths:
  - "backend/Src/TimeOps.Docker/**"
  - "backend/Src/TimeOps.Infra/Docker/**"
  - "backend/Src/TimeOps.Infra/Services/Docker/**"
  - "backend/Src/TimeOps.Application/Features/Docker/**"
  - "backend/Tests/TimeOps.Docker.Tests/**"
---

# Docker engine rules

Design: `docs/superpowers/specs/2026-12-04-docker-target-design.md`; API: `docs/api/docker.md`.

## Boundary

- `TimeOps.Docker` references **no** TimeOps project (not Provisioning), no EF Core, no ASP.NET, no NuGet package.
- It persists nothing and reaches a host only through `IDockerShell`; Infra implements it over the server's SSH.NET
  session with the pinned host key (`Infra/Docker/DockerHostSessions`): `RunAsync` (scripts) and `OpenStreamAsync` (a
  byte stream, exec channel without a PTY, for `docker system dial-stdio`).
- **Docker API only over SSH** (spec `2026-12-05-docker-container-exec-design.md`): `DockerApiConnection` (a minimal
  HTTP/1.1 client, no NuGet) talks to the daemon's unix socket through `dial-stdio`; never over TCP (no daemon setting,
  no port). Used for container shells (`DockerClient.Exec.cs`), host containers / images / volumes / networks, the host overview (`/info`, `/system/df` without volumes unless asked, build cache prune) and container inspect; later stats / events. Compose stays on
  scripts. Container shells are their own service, `IDockerContainerShellService` (host lookup, `ContainerRef`, audit), which
  opens through `IContainerShellOpener` (Application) / `DockerApiContainerShellOpener` (Infra: replace that class to
  change the transport) and hands the session to `ITerminalService.AttachAsync` (generic: limits, events, close).
- **Agentless** (AGENTS.md "Decisions"): nothing is installed on the host; state is pulled (`compose ps`) after a run,
  on "Refresh", and by `DockerAppHealthWorker` (every `ISettingsService.GetDockerHealthCheck().Interval`, default 5
  minutes, calling `IDockerAppService.RefreshAsync` for deployed applications; decided 2026-12-05), never pushed by an
  agent. Refresh and runs record the health in `app_health` (`DockerAppHealth`, spec
  `2026-12-05-app-health-monitoring-design.md` phase 2).
- **Container snapshot** (spec `2026-12-20-docker-app-resource-view-design.md`): after `compose ps`, Refresh and runs read
  each container's inspect on the same session (`Infra/Docker/DockerContainerDetailsReader`, best effort: a 404 or a
  failure never fails the caller) and store it in `containers_json` through `DockerMappings.WriteContainers` (the one
  writer): over `DockerApp.ContainersJsonMaxLength` the details are dropped first, then the last containers. Health is
  still classified from `compose ps` alone.
- **Stats** (same spec): `DockerApiSession.ContainerStatsAsync` (CPU as `docker stats`, memory without inactive file
  cache), read by the host-level `IDockerContainerService.GetStatsAsync`; the app page asks `IDockerAppStatsService`, which
  takes the running containers from the snapshot, never from the request. One `ICacheService` entry per host and container
  set (`DockerContainerKey.StatsCacheKey`: container ids, else names; `StatsTtl` 15 s), so concurrent pages share one read
  and a failed read caches nothing. It is a **display cache**: it decides nothing (`.claude/rules/jobs.md` "Coordination"
  is about who runs what).

## Remote commands

- The command line is always `DockerScripts.Runner` or the constant `DockerScripts.DialStdio` (no value in either). The
  script travels on stdin into a private temp file, like the provisioning engine's; Docker API values travel in HTTP
  requests over the `dial-stdio` stream (a validated `ContainerRef` URL-encoded in the path, JSON bodies), never in a
  command line.
- Container shells: Docker does not stop an exec whose client left, so each shell carries `TIMEOPS_EXEC=<marker>` and
  closing the session runs a fixed cleanup exec (`HUP` to the marked processes). Shell input and output are never logged
  or stored; opening is audited (`docker.exec`) before any output.
- Every value (project name, compose file, wait seconds) is a base64-encoded variable assignment at the top of the
  script (`DockerScripts.Build`); the compose file stays base64 until `printf … | base64 -d` writes or pipes it, so the
  remote shell never parses it. Scripts are constants; never interpolate a value into one.
- The daemon is reached as `docker`, else `sudo -n docker` (never a password prompt). Missing docker / daemon access /
  compose plugin / container map to fixed exit codes and messages (`DockerFailure`). Container scripts
  (`DockerClient.Containers.cs`: logs, later list / inspect / images) run without the compose check
  (`DockerScripts.Build(compose: false)`) and take a container only as a validated `ContainerRef`.
- Two levels of services: host level (`IDockerContainerService`: any container of a host, by name or id;
  images, volumes and networks in their own services) and application level (`IDockerAppService`). Application pages call the host-level services
  with their containers' names; never duplicate a host-level read in an application service.
- The compose project is `DockerApp.ComposeProject`, never the name (spec `2026-12-09-docker-compose-project-names-design.md`):
  a new user application's is its name plus a random suffix, set on create and never changed; system applications
  (`timeops-proxy`, `timeops`) keep their name. Every host-side lookup (runs, `compose ps`, start / stop / restart,
  volumes, `DockerOwnership.ByProject`) reads it; the name stays for display, the shared network alias and route files.
- Project files live in `$HOME/.timeops/docker/<project>/compose.yaml` (directory 700, file 600, temp file + rename).
  Uninstall is `compose down --remove-orphans`: volumes and the directory are kept (they may hold data).
- A project of the same name not started from TimeOps' file is never taken over (`EnsureOwnedAsync`).
- Plan output is `compose config --services` / `--images` only (the resolved config may show values), plus the
  changes of `compose --dry-run up -d --remove-orphans` (`DockerClient.ParsePlan`: progress verbs per object, strongest
  action wins; compose's own dry-run lines are not logged, one summary line per change is). Apply runs the same dry run
  before writing, so every apply records its changes.
- Every command has a timeout and the run's `CancellationToken`.
- **A stop reaches docker** (fixed 2026-12-12): the runner starts with `exec` (dash, Debian's `/bin/sh`, does not
  replace itself with the last command of `-c`, so a signal would stop only the login shell), and long compose commands
  (`pull`, `up`, `down`) run through the prelude's `timeops_run`: in the background with the script `wait`ing, so the
  TERM / INT / HUP traps pass the signal on to compose (sudo relays it). Containers already started stay. Wrap any new
  long command the same way; short reads (check, validate, dry run, ps, logs) run directly.
- **Pull falls back to the host's image** (2026-12-14): `pull --ignore-pull-failures`, then every image of
  `config --images` must answer `image inspect`; one with no `RepoDigests` (built or loaded on the host) gets the log
  line "on this host only", one that is missing fails the step with its name. A registry still reached gives the
  newest image; a registry that fails leaves the host's copy in use (compose's pull error stays in the log).

## Environments

Spec: `docs/superpowers/specs/2026-12-09-docker-app-environments-design.md`.

- Docker applications use the workspace's one `environments` list (never an environment table per runtime):
  `DockerApp.EnvironmentId` (single-column FK `SET NULL`), placement through `EnvironmentPlacement.MatchDockerHost`
  (rules with `target = docker_host`; cluster rules never match a host), checked on every save like Kubernetes apps.
- Apply and uninstall runs of a protected environment need `StartDockerAppRunRequest.ConfirmEnvironment` (delete with
  uninstall passes it to its run). `StartApprovedAsync` (pipelines: permissions checked earlier, nobody signed in) skips
  the permission check, never the environment's name. System applications have no environment (`DOCKER_APP_SYSTEM_ENVIRONMENT`), so
  TimeOps' own runs (proxy) never wait for a confirmation.

## Volumes

Spec: `docs/superpowers/specs/2026-12-08-docker-volumes-tab-design.md`.

- Volumes are read from the daemon on demand through the Docker API (`DockerClient.Volumes.cs`: a project's volumes by
  the compose label `DockerLabels.ComposeProject`, its containers' mounts with one `GET /containers/json?all=true`, sizes
  from `/system/df?type=volume` only when asked), never stored. Host-level service `IDockerVolumeService`; the app page
  passes its compose project.
- **Deletion rule** (changed 2026-12-08 with the host pages): any volume no container uses may be deleted, the person
  is responsible; Docker answers 409 for one in use (stopped containers count). **TimeOps' own** volumes (project
  `timeops`, its database) are never deleted (`DOCKER_VOLUME_NOT_DELETABLE`). Audited `docker.volume.delete` after the
  removal. Bind mounts are shown only, never removed.
- Deleting an application may remove its compose project's volumes (`?deleteVolumes=true`, before the row; any failure
  keeps the application). Uninstall alone never does.
- `DockerApp.OnHost` (deployed, or containers seen: a failed first apply leaves them) is the one rule for "something may
  run on the host": uninstall is allowed, and delete needs `?uninstall=true` or `?forget=true`. Delete with uninstall
  queues the ordinary uninstall run and waits for it (status read untracked); never a `compose down` outside a run.

## Host pages: containers, images; app start / stop / restart

Spec: `docs/superpowers/specs/2026-12-08-docker-host-pages-design.md`.

- Host-level services read and change the daemon through the Docker API (`DockerClient.HostObjects.cs`), nothing stored:
  `IDockerContainerService` (list, get (inspect), actions, delete, logs), `IDockerImageService` (list, delete, prune),
  `IDockerVolumeService`, `IDockerNetworkService` (list with attached containers and address pool use, delete, remove
  unused). Networks by id only (`NetworkRef`); **unused** = no container attached, running or stopped (TimeOps decides,
  never `docker network prune`); Docker's built-in networks and TimeOps' own (owner label) are protected
  (`DockerOwnership.IsProtectedNetwork`); no network is deleted while an application run is active on the host
  (`DOCKER_APP_HOST_BUSY`: compose creates a project's network before its containers). **A container's
  environment, command, entrypoint, arguments and health-check output are never read**: the inspect body records
  (`DockerClient.Inspect.cs`) have no such properties, so the values are never even deserialized (spec
  `2026-12-10-docker-container-detail-and-networks-design.md`). Containers by `ContainerRef`, images by id only (`ImageRef`, `sha256:` + 64 hex), all in the
  HTTP path; 404 / 409 / 304 are results, not exceptions.
- **Who owns what** is decided in one place, `DockerOwnership.ManagedBy` (Application): the compose project label against
  the workspace's applications on that host (`IDockerAppRepository.ListOnHostAsync`); project `timeops` = TimeOps itself
  and `timeops-proxy` = the proxy even before they exist as applications.
- **TimeOps itself is protected** (`DockerOwnership.IsProtected`): its container is never started, stopped, restarted or
  deleted and its volumes never deleted from TimeOps. Everything else is allowed (the UI confirms, the consequence explained; delete is
  type-to-confirm); a container of an application with an active run is refused (`DOCKER_APP_RUN_ACTIVE`).
- Every change is audited after it happened (`docker.container.*`, `docker.image.delete` / `prune` / `tag` / `untag`,
  `docker.network.delete`).
- **An image's environment, command and entrypoint are never read** either (`DockerClient.Images.cs`: the inspect body
  records have no such properties). Image tags (`ImageTagRef`, the one check) go only in the escaped URL path or a query
  value; removing an image's only tag is refused (`DOCKER_IMAGE_LAST_TAG`: that is Delete image, with its in-use check).
- Application start / stop / restart (`IDockerAppControlService`) reuse the container actions: the app's containers in
  `ComposeOrder.StartOrder` (`depends_on`), stop reversed, restart = stop all then start all, then `RefreshAsync`. Not
  runs (no log, no host lock); system applications refused.

## Runs

- `DockerAppRunExecutionService` (Infra) runs the run's snapshot. **Runs queue per Docker host** (spec
  `2026-12-14-docker-run-queue-design.md`): starting one never answers "busy"; one running run per host (filtered unique
  index `ux_docker_application_runs_active_host`, `status = 'running'`), started in the order queued, and none while a
  provisioning run is queued or running on the host's server (the claim, `TryClaimRunAsync`). A provisioning run still
  refuses to start while a Docker run is queued or running there (`RUN_DOCKER_BUSY`). Host-level changes (proxy settings,
  build cache prune, network delete / prune) still refuse while a run is queued or running (`DOCKER_APP_HOST_BUSY`).
  Worker: `DockerAppRunWorker` (`LeasedRunWorker`; wakes the queued runs after each run and on every sweep).
- The compose file is `ISecretProtector` ciphertext (purpose `docker-compose`) on the application and on each run;
  decrypted in memory for the response and the script only; TimeOps never logs it. Docker's own output (run log,
  the last stderr line in a failure message) is stored as is and may quote a line of the file.

## Secrets

Spec: `docs/superpowers/specs/2026-12-04-docker-secrets-design.md`.

- `${{ secrets.NAME }}` follows the Helm values rules (`SecretPlaceholders.ScanValues`, any string value, never keys);
  `DockerSecrets` (Application) is the one place that collects names, builds the host compose file
  (`${TIMEOPS_SECRET_NAME}`, other `${{` written `$${{`) and the env file.
- Values travel only in the script's base64 `TIMEOPS_DOCKER_ENV_B64` into `.timeops.env` (600) or a temp file (plan),
  never in the compose file, a log line or the command line. `ComposeEnvFile` is the one encoder (double quoted;
  `\r` refused); change it only together with `RealDockerTests`.
- Between runs `.timeops.env` holds the values in plain text (mode 600, login user only), like a compose file with
  passwords would; uninstall removes it. The runner `exec`s the script with its own file as `$1`, and the
  script removes that file (base64 values) first.
- Masking has `ValueMask`'s limits: values shorter than `ValueMask.MinLength` are not masked, and a value echoed in
  another encoding (compose's `$$`) is not recognised.
- "In use" checks for Docker applications use their **current** groups only (Kubernetes applications also check the
  groups of their last successful apply, for save and apply): a run repeated from an older run fails cleanly when a
  secret it used was deleted. Phase 2b adds save and apply and the "used by" lists.
- Resolution goes through `SecretResolution` / `ISecretResolutionService`; the run checks groups again (deleted,
  scoped) and masks every value (`ValueMask`). Docker applications attach only groups without scopes until Docker host
  scopes exist (phase 2b).
- **Variables** (`${{ vars.NAME }}`, not secret) take the same path: `${TIMEOPS_VAR_NAME}` (`ComposeEnvFile.VariablePrefix`),
  same env file, resolved by `GroupResolution`, never masked, recorded on the run with their values.
- **Inline configs do not recreate by themselves** (checked with Compose 2.32.4): a new `content:` of a config, through a
  variable or a literal edit, leaves the running container as it is; a new `environment:` value does recreate it.
  `DockerConfigRollout` therefore writes the label `io.timeops.values-checksum` on services using a config that holds a
  variable or secret (a secret counts by id + version, **never its value**: labels are readable by anyone who can inspect
  the container). Only the host's copy has it, not the stored compose file. Covered by `RealDockerTests`.

## Proxy and domains

How it works (diagrams): `docs/proxy.md`. Spec: `docs/superpowers/specs/2026-12-05-docker-domains-design.md`; API:
`docs/api/docker.md` "Proxy", "Domains". Update `docs/proxy.md` when the flow changes.

- One proxy per host: the system Docker app `timeops-proxy` (`DockerAppRole.Proxy`, template category `system`, hidden
  from the template list and refused on create). Traefik **file provider only**: never mount `docker.sock`, never use
  labels, never rewrite the user's compose file. Anything that needs the proxy asks `IDockerProxyLocator` (the one
  function); constants in `DockerProxy`.
- Domains are not app runs: a save stores the domain **and an outbox message `docker.route_sync` for the host in the
  same save** (`IOutbox.EnqueueAsync`), then calls `IOutboxSignal.Notify()` (`docs/docker-route-sync.md`,
  `docs/outbox.md`). Only `IDockerRouteSync` (run by `DockerRouteSyncHandler` under the per-host `route_sync_*` lease;
  `DockerRouteSyncWorker` is only the sweep that enqueues hosts with pending domains) touches the host:
  network connect / disconnect through the Docker API (`DockerApiSession`), route files through the fixed proxy
  scripts (file names validated by `DockerClient.IsValidProxyFile`, content as a base64 variable). Routes are
  rendered by `IProxyRouteRenderer` (YamlDotNet objects, never string concatenation of user values).
- Runs only mark domains pending (`MarkAppDomainsAsync`, `MarkHostDomainsPendingAsync`, after `FinishAsync`; uninstall
  too, so the sync records them inactive and removes the file under its lease) and publish a route sync message
  (`IOutbox.PublishAsync`); uninstall removes
  the app's routes first as well (best effort). The sync saves through `TrySaveDomainsAsync`
  (`change_token`), so it never overwrites a newer user change.
- `dynamic/` must belong to the login user: install writes `timeops.yaml` before the proxy's first `compose up`, and
  every apply run of the proxy app writes it again before `up` (a reinstalled host, the proxy dialog's **Apply proxy**
  for a stopped / unhealthy proxy; a missing bind mount source is created by Docker as root). The file scripts take a root-owned directory back with
  `sudo -n chown`, else fail with exit 95 (`DockerFailure.ProxyDirectoryUnwritable`, message with the manual fix).
- DNS checks go through `IDnsResolver` (DnsClient, resolvers from `ISettingsService.GetDomains()`); never block a save.
- Certificate status (spec `2026-12-06-certificates-design.md`): `DockerCertificateProbe` does a TLS handshake with SNI
  through an SSH local forward to the host's `127.0.0.1:443` (`ITlsInspector`, `CertificateClassifier`: the one
  mapping); nothing is installed on the host and no key is read. An unreachable probe is `not_checked` and never hides
  the last status (`DockerAppDomain.RecordCert`). `IDockerCertificateCheck` records and saves through
  `TrySaveRouteResultsAsync`; `DockerCertificateWorker` (no lease: read-only) drives it. Switching the CA moves
  `acme.json` aside with a fixed script (exit 96 `DockerFailure.ProxyAcmeUnwritable`) before the proxy's apply run.
- Renewal stays the proxy's job (no "renew now"): each probe stores `cert_renew_by` (`CertificateRenewal`, the one formula);
  past it with the same certificate the check only reads the proxy's ACME log line (`ProxyAcmeError`) into `cert_error`
  and the API reports `certRenewalOverdue`. Never force a renewal by editing `acme.json` or restarting the proxy for it.
- TimeOps itself is the system Docker app `timeops` (`DockerAppRole.Instance`, `InstanceDomain` constants, spec
  `2026-12-07-instance-domain-design.md`): created deployed by Settings → Instance domain on the host where install.sh's
  compose project `timeops` runs, never planned, applied or uninstalled, hidden from the list; update / delete / runs
  answer `DOCKER_APP_SYSTEM`, the name is reserved (`DOCKER_APP_NAME_RESERVED`). Its one domain goes through
  `IDockerAppDomainService` like any other. Change the names only together with `deploy/docker/install.sh`.
- Base domains (`base_domains`, spec `2026-12-07-base-domains-design.md`) are one table for every runtime (exactly one of
  `docker_host_id` / `cluster_id`, check constraint): never a column on `docker_hosts`. They only suggest names; a domain
  made from one is an ordinary `docker_application_domains` row with no reference back, and a base domain never
  touches the host or the proxy.

## Templates

Spec: `docs/superpowers/specs/2026-12-04-docker-templates-design.md`.

- Built-in templates are embedded YAML (`TimeOps.Application/Features/Docker/Templates/*.yaml`, `DockerTemplateCatalog`),
  parsed strictly; adding a template is adding a file (and a test that renders it). Bump `metadata.version` when its
  compose changes.
- A generated secret is drawn again until it passes the input's own checks (`DockerTemplateRenderer.Generate`): a
  template may give a secret input a pattern (SQL Server's password policy) and leave it empty by default.
- A secret input is either generated (`generate`) or **required** (`required: true`, no `generate`: a value only the user
  has, such as a tunnel token; added 2026-12-18): empty on create is refused (`DockerTemplateRenderer.MissingRequiredSecrets`),
  never generated; empty on edit keeps the value like any secret.
- `DockerTemplateRenderer` is the one renderer: `{{ inputs.NAME }}` only inside parsed string scalars (written double
  quoted), never by text substitution; an entry using an empty optional input is dropped.
- A secret input is a workspace secret when its whole value is `${{ secrets.NAME }}` (`DockerTemplateRenderer.ReferencedSecret`,
  the one rule; the frontend's `isSecretReference` mirrors it), else a value stored encrypted on the application
  (`template_values_ciphertext`, purpose `docker-template-values`), rendered as `${TIMEOPS_INPUT_NAME}` and written to the
  env file by each run (snapshot on the run, masked). A value with any other `${{` is refused. The template code never
  writes a secret value into the compose file. Revealing a stored value is audited before it is returned.
- The rendered compose file is stored like a pasted one; runs and the engine do not know about templates.
- Resource limits (template applications only, spec `2026-12-08-docker-resource-limits-design.md`): `DockerApp.MemoryLimitMib` /
  `CpuLimitMillicores` (+ advanced `MemoryReservationMib`, `MemorySwapMib` = swap alone, rendered as memory + swap,
  `CpuShares`, `Cpuset`; never swappiness: cgroup v2 discards it), written by `DockerTemplateRenderer` as
  `deploy.resources.limits` / `reservations`, `memswap_limit`, `cpu_shares`, `cpuset` under every service (parsed
  nodes, never text); a template's compose may not declare `deploy.resources` (the parser refuses it). Compose
  applications write their own; a limit on one is `DOCKER_APP_LIMITS_TEMPLATE_ONLY`.
- A template's optional `web` section (`service`, `port`: its web interface) is the default target of a new domain
  (`DockerAppDomainService.DefaultPortFor`: web, then connection, then the first container port) and joins the shared
  network.
- A template's optional `connection` section (strictly parsed) drives the response's `connection` block
  (`DockerMappings.Connection`, the one place): host and port from the last `compose ps` ports, the password only named
  (stored input or workspace secret), never included. Ports come from compose's `Publishers` (`DockerClient.ParseContainers`).

## Shared network

Spec: `docs/superpowers/specs/2026-12-08-docker-shared-network-design.md`.

- System names are constants of the engine that owns them: `DockerNetworks.Shared` (`timeops-network`),
  `OwnerLabel` / `OwnerValue`, `Driver`; never a literal elsewhere. `deploy/docker/install.sh` repeats them
  (`InstallScriptTests` keeps them in step): change both together.
- Ensure is **check, then create only when missing**: `DockerApiSession.EnsureNetworkAsync` returns `Created = false`
  silently for an existing network (made by hand too) and for a create answering "already exists"; only other failures
  throw. Infra calls it only through `DockerSharedNetwork` (host Check, "Check Docker" of every plan and apply; logs only
  a creation). The network is never removed.
- Only template applications with a `connection` or a `web` section join it (`DockerTemplate.SharedNetworkService`: the
  connection's service, else the web interface's; spec `2026-12-08-docker-app-templates-design.md`), after `up`, with
  `network connect` and the alias `<application name>` (step `DockerAppRunSteps.JoinNetwork`; a failure fails the run). Never add the network to a
  template's or a user's compose file (compose would register every service name on it).
- That service resolves names through both networks, and another application's alias on the shared network wins over
  a private service of the same name (seen 2026-12-09: WordPress reached another app called `mariadb`). So **every other
  service of such a template has a name no application can have**: an underscore (`app_db`, `task_runners`;
  application names are `[a-z0-9-]`). `BuiltInTemplates_PrivateServicesOfASharedNetworkTemplate_CannotBeAnApplicationName`
  checks it.

## Tests

- Engine tests run the real scripts in a local `sh` with a fake `docker` (and a failing `sudo`) first on the `PATH`
  (`LocalDockerHost`); no Docker, no SSH, no network. `RealDockerTests` runs the same scripts against the machine's
  Docker when `TIMEOPS_DOCKER_E2E=1` (pulls `nginx:alpine`; run it after changing a script).
- Integration tests (`DockerApiFactory`) answer the scripts with `FakeDockerDaemon` through
  `FakeSshConnector.ProfileRunner`.
