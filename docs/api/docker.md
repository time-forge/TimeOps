# Docker API

**Docker hosts** are servers running Docker; **Docker applications** (C# `DockerApp`) are Docker Compose projects
TimeOps deploys to them over SSH, with no agent on the server. All routes are workspace-scoped and need a session
(`docs/api/auth.md`). Design: `docs/superpowers/specs/2026-12-04-docker-target-design.md`. Types: `pnpm gen:api`.
Enums are snake_case strings.

## Docker hosts

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts` | `DockerHostResponse[]` by name | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{id}` | `DockerHostResponse` | 404 `DOCKER_HOST_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts` | `CreateDockerHostRequest { serverId, name? }` (empty name = the server's) → `DockerHostResponse`. Checks Docker once over SSH; a failed check (no Docker, no daemon access, SSH down) is recorded in `checkError`, not an error | 400 `VALIDATION_FAILED`, 404 `SERVER_NOT_FOUND`, 409 `DOCKER_HOST_SERVER_TAKEN` (one host per server) / `DOCKER_HOST_NAME_TAKEN` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{id}/check` | → `DockerHostResponse` with `dockerVersion`, `composeVersion`, `usesSudo`, `checkedAt`, `checkError` | 404 `DOCKER_HOST_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/docker-hosts/{id}` | 204; the server and what runs on it stay | 404 `DOCKER_HOST_NOT_FOUND`, 409 `DOCKER_HOST_HAS_APPLICATIONS` |

Deleting a server that is a Docker host answers 409 `SERVER_HAS_DOCKER_HOST` (`docs/api/servers.md`); starting a
provisioning run on it while a Docker application run is active answers 409 `RUN_DOCKER_BUSY`.

## Containers of a Docker host

Any container the host's daemon runs (by name or id), not only Docker applications'. Read and changed through the
Docker API over SSH on each request; nothing is stored. Service: `IDockerContainerService`. Spec:
`docs/superpowers/specs/2026-12-08-docker-host-pages-design.md`.

`managedBy` (containers, volumes): `{ kind, appId, appName, project }`, `kind` = `app` (a Docker application of this
workspace: its compose project is the app's name on that host), `proxy`, `instance` (TimeOps itself, project `timeops`:
protected), `project` (a compose project TimeOps does not manage), `docker` (Docker's built-in networks) or `none`. A
network with TimeOps' owner label (`timeops-network`) is `instance`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/containers` | `DockerHostContainerListResponse { items }`: every container, running or not: `id`, `name`, `image`, `imageId`, `state` (Docker's: `running`, `exited`, …), `status`, `createdAt`, `ports`, `project`, `service` (compose labels), `managedBy` | 404 `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/containers/actions` | `DockerContainerActionRequest { action: start \| stop \| restart, containers: [1–50 names, in order] }` → 204. Every container is checked first (exists, not TimeOps itself, its application has no active run), then each runs in order (stop / restart give 10 s before a kill; already started / stopped is fine). Audited per container `docker.container.start` / `stop` / `restart` (target `DockerContainer/<hostId>/<name>`, details: project) | 400 `VALIDATION_FAILED`, 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_CONTAINER_NOT_FOUND`, 409 `DOCKER_CONTAINER_PROTECTED` / `DOCKER_APP_RUN_ACTIVE`, 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/containers/{name}` | 204. Removes the container, running or not; its named volumes stay. Same checks; audited `docker.container.delete` | as above |
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/containers/{container}` | `DockerContainerDetailResponse`: Docker's inspect without what may hold secrets (**environment, command, entrypoint, arguments and health-check output are never read**): `id`, `name`, `image`, `imageId`, `state`, `exitCode` (exited / dead only), `restartCount`, `createdAt`, `startedAt`, `finishedAt` (null = never), `restartPolicy { name, maximumRetryCount }`, `health { status, failingStreak }` (null = no health check), `memoryLimitBytes` / `nanoCpus` (null = no limit), `ports`, `mounts [{ type, name, source, destination, readOnly }]`, `networks [{ name, ipAddress, aliases }]`, `labels`, `project`, `service`, `managedBy`. Not audited | 400 `VALIDATION_FAILED`, 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_CONTAINER_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/containers/{container}/logs?tailLines=&sinceSeconds=&timestamps=` | `DockerContainerLogResponse { text, truncated }`: the last `tailLines` (1–5000, default 500) lines of `docker logs`, stdout and stderr merged as they came; `sinceSeconds` (1–2592000) = only that recent; `timestamps` prefixes each line. At most 1 MiB: `truncated` = the start was cut. No follow: the page reads again while Live (every 10 s, one SSH session per read). Shown only, never logged or stored by TimeOps | 400 `VALIDATION_FAILED` (`container` not a docker name or id: letters, digits, `_ . -`, starting with a letter or digit; ranges), 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_CONTAINER_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |

## Volumes of a Docker host

A compose project's volumes, read from the daemon through the Docker API over SSH on each request; nothing is stored.
Service: `IDockerVolumeService` (host level: the app page passes its app name as `project`). Spec:
`docs/superpowers/specs/2026-12-08-docker-volumes-tab-design.md`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/volumes?project=&sizes=` | `DockerVolumeListResponse { project, volumes, binds }`; no `project` = every volume of the host. `volumes`: the named volumes labelled with the project (kept ones after an uninstall too), with `managedBy`: `name`, `volume` (compose key), `driver`, `createdAt`, `mountpoint` (host path, root only), `sizeBytes` (only with `sizes=true`: Docker walks the files, slow on large volumes), `mounts` (service, container, destination, readOnly: every container of the project, running or stopped), `deletable` (no container uses it and it is not TimeOps' own). `binds`: the containers' bind mounts (host `source`, `destination`, `readOnly`) | 400 `VALIDATION_FAILED` (`project` not an application name), 404 `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/volumes/{name}` | 204. Removes the volume (its data is gone): any volume no container uses (the person is responsible), except TimeOps' own (its database). Audited `docker.volume.delete` (target `DockerVolume/<hostId>/<name>`, details: project) | 400 `VALIDATION_FAILED` (not a volume name), 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_VOLUME_NOT_FOUND`, 409 `DOCKER_VOLUME_IN_USE` (names the containers; uninstall first) / `DOCKER_VOLUME_NOT_DELETABLE` (TimeOps' own volume), 502 `DOCKER_HOST_UNREACHABLE` |

## Overview of a Docker host

Service: `IDockerHostOverviewService` (Docker API over SSH + the server's latest monitoring sample, nothing stored).
Spec: `docs/superpowers/specs/2026-12-10-docker-host-overview-design.md`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/overview?volumes=` | `DockerHostOverviewResponse`: `serverId`; `daemon { version, os, kernel, storageDriver, dataRoot, cpus, memoryBytes, containersRunning, containersPaused, containersStopped, images }` (`/info`); `addressPools` (as on the Networks list; null when unreadable); `usage [{ kind, count, active, sizeBytes, reclaimableBytes }]` for `images`, `containers`, `volumes`, `build_cache` (`/system/df` without volumes; volume sizes null unless `volumes=true`, which can take minutes on large volumes). Reclaimable as `docker system df`: images not used by a container, writable layers of stopped containers, volumes no container uses, build cache not in use; `disk { mountPoint, totalBytes, usedBytes, sampledAt }`: the sampled filesystem holding `dataRoot` (longest mount point that is a prefix of it), null without a sample | 404 `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/build-cache/prune` | `DockerBuildCachePruneResponse { deleted, reclaimedBytes }`: removes every build cache entry not in use (`/build/prune?all=true`). Audited `docker.build_cache.prune` (target `DockerHost/<hostId>`, details: deleted, reclaimedBytes) | 404 `DOCKER_HOST_NOT_FOUND`, 409 `DOCKER_APP_HOST_BUSY` (a run may be building), 502 `DOCKER_HOST_UNREACHABLE` |

## Images of a Docker host

Service: `IDockerImageService` (Docker API over SSH, nothing stored).

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/images` | `DockerImageListResponse { items }`: `id` (`sha256:…`), `tags` (empty = untagged), `sizeBytes`, `createdAt`, `containers` (the containers, running or stopped, made from it), `labels` (the image's labels as built, `{}` when none; an image TimeOps built has `io.timeops.build` = the build id, see `docs/api/builds.md`) | 404 `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/images/{id}` | `DockerImageDetailResponse`: `id`, `tags`, `digests`, `createdAt`, `architecture`, `variant`, `os`, `sizeBytes`, `layers` (count), `exposedPorts` (`80/tcp`), `user`, `workingDirectory`, `labels`, `containers` (running or stopped, made from it). **Never** the image's environment, command or entrypoint (a Dockerfile `ENV` may hold a value): they are not even read | 400 `VALIDATION_FAILED` (not `sha256:` + 64 hex), 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_IMAGE_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/images/{id}/tags` | `DockerImageTagRequest { reference }` (`[registry[:port]/]name:tag`, name lower case) → `DockerImageDetailResponse`. Docker moves a tag another image had. Audited `docker.image.tag` (target `DockerImage/<hostId>/<id>`, details: tag) | 400 `VALIDATION_FAILED`, 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_IMAGE_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/images/{id}/tags?reference=` | `DockerImageDetailResponse`: the image without that tag (it keeps the others). Its only tag is refused (that would delete the image: use DELETE of the image). Audited `docker.image.untag` (target and details as tag) | 400 `VALIDATION_FAILED`, 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_IMAGE_NOT_FOUND` / `DOCKER_IMAGE_TAG_NOT_FOUND`, 409 `DOCKER_IMAGE_LAST_TAG`, 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/images/{id}` | 204. Removes the image with every tag of it when no container uses it. Audited `docker.image.delete` (target `DockerImage/<hostId>/<id>`, details: tags) | 400 `VALIDATION_FAILED` (not `sha256:` + 64 hex), 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_IMAGE_NOT_FOUND`, 409 `DOCKER_IMAGE_IN_USE` (names the containers), 502 `DOCKER_HOST_UNREACHABLE` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/images/prune` | `DockerImagePruneResponse { deleted, reclaimedBytes }`: removes every image no container uses (tagged ones too). Audited `docker.image.prune` (target `DockerHost/<hostId>`, details: deleted, reclaimedBytes) | 404 `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |

## Networks of a Docker host

Service: `IDockerNetworkService` (Docker API over SSH, nothing stored). Specs:
`docs/superpowers/specs/2026-12-10-docker-container-detail-and-networks-design.md`,
`docs/superpowers/specs/2026-12-10-docker-network-cleanup-design.md`. **Protected** networks are never deleted: Docker's
built-in `bridge` / `host` / `none` and those with TimeOps' owner label (`timeops-network`). **Unused** = no container
attached (running or stopped) and not protected. Deleting refuses while an application run is queued or running on the
host (compose creates a project's network before its containers).

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/networks` | `DockerHostNetworkListResponse { items, addressPools }`: `id`, `name`, `driver`, `scope`, `internal`, `createdAt`, `subnets`, `managedBy`, `containers [{ container, ipAddress }]`, `unused`, `protected`; `addressPools { configured, subnets, used }` (the daemon's default address pools, else Docker's built-in ones: 31 subnets; `used` = networks with a subnet inside them; null when the daemon's info cannot be read) | 404 `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/networks/{id}` | 204. Removes an unused network by id (full or a prefix of at least 12 hex digits). Audited `docker.network.delete` (target `DockerNetwork/<hostId>/<name>`, details: networkId, project) | 400 `VALIDATION_FAILED` (not 12–64 lowercase hex), 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_NETWORK_NOT_FOUND`, 409 `DOCKER_NETWORK_PROTECTED` / `DOCKER_NETWORK_IN_USE` (names the containers; also Docker's "active endpoints") / `DOCKER_APP_HOST_BUSY`, 502 `DOCKER_HOST_UNREACHABLE` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/networks/prune` | `DockerNetworkPruneResponse { deleted }` (names; empty when none): the networks unused when the request runs (read again on the host), deleted one by one; one Docker refuses meanwhile is skipped. Each audited `docker.network.delete` | 404 `DOCKER_HOST_NOT_FOUND`, 409 `DOCKER_APP_HOST_BUSY`, 502 `DOCKER_HOST_UNREACHABLE` |

## Docker applications

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-apps?page=&pageSize=&dockerHostId=&environmentId=&search=&sortBy=&sortDesc=` | `PagedResponse<DockerAppSummaryResponse>` (`template`: the template name, null for a compose file; `environment`); `environmentId` keeps the applications of that environment; `search` matches the name; `sortBy` a field of the summary (`name` default) | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-apps/{id}` | `DockerAppResponse` (compose file decrypted; `composeUnreadable` when the keys changed; `composeProject`: the compose project on the host, the name plus a random suffix, spec `2026-12-09-docker-compose-project-names-design.md`) | 404 `DOCKER_APP_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-apps` | `CreateDockerAppRequest { dockerHostId, name, compose, timeoutSeconds?, variableGroupIds?, template?, inputs?, secretInputs?, limits?, environmentId? }` → `DockerAppResponse` (`variableGroupIds`, `secretRefs`, `template`, `templateVersion`, `inputs`, `templateSecrets`, `connection`, `limits`, `environment`; see "Containers and ports", "Resource limits", "Environments"). Exactly one of `compose` / `template` (see "Templates"). `variableGroupIds` null = the default group | 400 `VALIDATION_FAILED` (name not a DNS label; neither or both of `compose` / `template`; compose empty, > 64,000 bytes, not YAML, without a `services` mapping, or a malformed / misplaced secret reference) / `DOCKER_APP_SECRET_UNKNOWN` (a referenced secret is in none of the attached groups; the closest name is suggested) / `DOCKER_APP_VARIABLE_GROUP_UNKNOWN` / `DOCKER_APP_VARIABLE_GROUP_SCOPED` (a group with scopes) / `DOCKER_APP_TEMPLATE_UNKNOWN` / `DOCKER_APP_TEMPLATE_INPUT_INVALID` (`details`: `inputs.<name>` → messages) / `ENVIRONMENT_NOT_ALLOWED` (an `only` rule of the host), 404 `DOCKER_HOST_NOT_FOUND` / `ENVIRONMENT_NOT_FOUND`, 409 `DOCKER_APP_NAME_TAKEN`; 400 `DOCKER_APP_NAME_RESERVED` (the name `timeops`, see "Instance domain") |
| PUT | `/api/v1/workspaces/{ws}/docker-apps/{id}` | `UpdateDockerAppRequest { compose, timeoutSeconds?, variableGroupIds?, inputs?, secretInputs?, limits?, environmentId? }` → `DockerAppResponse`; `compose` for compose applications, `inputs` for template applications; null groups = keep; null `limits` = keep; **null `environmentId` = none** (like Kubernetes applications: send the current one to keep it); takes effect on the next run | 409 `DOCKER_APP_SYSTEM` (the instance application, see "Instance domain"); 400 as POST (secret, template, limits and environment codes included) / `DOCKER_APP_SYSTEM_ENVIRONMENT` (an environment for the proxy) / `DOCKER_APP_TEMPLATE_MISMATCH` (`compose` for a template application or `inputs` for a compose one), 404 `DOCKER_APP_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-apps/{id}/start` \| `stop` \| `restart` | → `DockerAppResponse` (containers read again, health recorded): the app's containers through the host's container actions in dependency order (`depends_on`: start dependencies first, stop them last; restart = stop all, then start all). Not a run: no log, no host lock; saved changes are not applied | 404 `DOCKER_APP_NOT_FOUND`, 409 `DOCKER_APP_SYSTEM` (proxy, TimeOps) / `DOCKER_APP_RUN_ACTIVE` / `DOCKER_APP_NO_CONTAINERS` (apply it first) / `DOCKER_CONTAINER_PROTECTED`, 502 `DOCKER_HOST_UNREACHABLE` |
| POST | `/api/v1/workspaces/{ws}/docker-apps/{id}/refresh` | → `DockerAppResponse`: reads the project's containers on the host now (`compose ps --all` over SSH, then each container's inspect through the Docker API on the same session, best effort) and stores them; also records the application's health (`docs/api/app-health.md`), as does the end of every run and the background worker (every 5 minutes) | 404 `DOCKER_APP_NOT_FOUND` / `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| GET | `/api/v1/workspaces/{ws}/docker-apps/{id}/stats` | → `DockerAppStatsResponse { containers: [{ container, cpuPercent, memoryUsedBytes, memoryLimitBytes, readAt }] }`: CPU (as `docker stats`: 100 = one full CPU) and memory (usage without the inactive page cache; the limit is the container's own, else the host's memory, as `docker stats` shows it; null only when Docker reports none) of the application's **running** containers, taken from its stored containers (never from the request), read through the Docker API over SSH (`GET /containers/{name}/stats?stream=false`, up to 4 in parallel on one connection). The result is reused for 15 s per host and set of containers (the application cache: memory per Api process, or Redis when the host chooses it), so polling pages share one read and a failed read is not cached; no running container = `[]` without touching the host. Any workspace member; not audited | 404 `DOCKER_APP_NOT_FOUND` / `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/docker-apps/{id}?uninstall=&forget=&deleteVolumes=&confirmEnvironment=` | 204. Allowed when nothing runs on the host (not deployed and no containers seen: a failed first apply leaves containers and counts as deployed); otherwise with `uninstall=true` (an uninstall run first, through the same path as the Uninstall button; **the request waits** for it, at most the app's timeout + 60 s) or `forget=true` (removes it from TimeOps, leaves the containers). Run history stays. `deleteVolumes=true` first removes the volumes of its compose project (each audited `docker.volume.delete`); any failure keeps the application (volumes removed before the failure stay removed) | 404 `DOCKER_APP_NOT_FOUND`, 409 `DOCKER_APP_DEPLOYED` / `DOCKER_APP_RUN_ACTIVE` / `DOCKER_APP_SYSTEM` (the instance application) / `DOCKER_VOLUME_IN_USE` (a container still mounts one: forget leaves them running) / `DOCKER_APP_UNINSTALL_FAILED` (the uninstall run failed, was cancelled or interrupted) / `DOCKER_APP_UNINSTALL_STILL_RUNNING` (not finished in time; it goes on): both with `details.runId`, nothing deleted, call again; also the run start errors (400 `ENVIRONMENT_CONFIRMATION_REQUIRED`: with `uninstall=true` in a protected environment, `confirmEnvironment` = its name), 502 `DOCKER_HOST_UNREACHABLE` (with `deleteVolumes`) |

Every container of `containers` (application and run) carries what `compose ps` reports (`service`, `name`, `image`,
`state`, `health`, `status`, `ports`, `networks`) and, since 2026-12-20, its inspect details: `id`, `imageId`,
`restartCount`, `exitCode` (exited / dead only), `startedAt`, `finishedAt`, `mounts [{ type, name, source, destination,
readOnly }]`. A detail is null (left out) when it was recorded before, when the inspect failed or the container was gone,
or when the details were dropped to fit the 32000-character column (details go first, containers only after them).

**Last run and pending changes** (list and detail): `lastRun` = `{ id, mode, status, at }` of the latest run of any
mode (`at` = finished, else started, else queued; null before the first run). `needsApply` = deployed, but the saved
configuration is not the one the host runs: it was saved after the last successful apply, or an older run was applied
again (`fromRunId`), or a variable it uses changed (`variablesChanged`). A plan or a failed apply leaves it as it was; an uninstall clears it (not deployed). Changed values
of workspace secrets are not tracked.

**Containers and ports.** `containers[]` = `{ service, name, image, state, health, status, ports[], networks }` as `compose ps --all`
showed them after the last run or refresh. `ports[]` = `{ hostIp, hostPort, containerPort, protocol: tcp | udp }` from
compose's `Publishers`: `hostPort` null and `hostIp` empty when the port is only exposed to the project network; a port
published on IPv4 and IPv6 is listed once per address (`0.0.0.0`, `::`). Containers stored before ports were recorded
have `ports: []` until the next run or refresh. `networks` = the networks the container is attached to (compose's
`Networks`, built-in `bridge` / `host` / `none` left out, sorted); null for containers stored before networks were
recorded (unknown until the next run or refresh).

**Connection** (template applications whose template has a `connection` section; null otherwise):
`{ scheme, service, internalHost, internalPort, externalHost, externalPort, database, user, passwordInput, passwordSecret, urlTemplate, sharedNetwork, sharedHost }`.
`internalHost:internalPort` = the service name and port inside the project network. `externalHost` / `externalPort`
come from the last container state: the published host port of that service's port (tcp); on every address
(`0.0.0.0`, `::`) → the Docker host's server address, on one address → that address; both null when not published (or
not seen yet). `database` / `user` = the input values. The password is never included: `passwordInput` names the
stored secret input (reveal it with the endpoint below), `passwordSecret` the workspace secret it references.
`urlTemplate` uses `{user}`, `{password}`, `{host}`, `{port}`, `{database}`, filled by the client (with `sharedHost`
when present, else the external address, else the internal one). `sharedNetwork` = `timeops-network` and `sharedHost` =
the application's name when the last container state shows the service's container on the shared network (see
"Shared network"); both null otherwise (not deployed yet, deployed before the network existed, or recreated outside
TimeOps: apply to join it). Other applications on the host reach it at `sharedHost:internalPort`.

**Shared network** (spec `docs/superpowers/specs/2026-12-08-docker-shared-network-design.md`): every Docker host has one
network owned by TimeOps, `timeops-network` (bridge, label `io.timeops.owner=timeops`; constants `DockerNetworks` in
`TimeOps.Docker`). It is ensured (checked, created only when missing, an existing one left as it is and nothing
logged) by **Check** on the host and in the step "Check Docker" of every plan and apply (the run logs
`Created timeops-network` only when it created it); never removed (uninstall, delete app and delete host leave it).
An apply of a template application with a `connection` section adds the step **Join timeops-network** after "Start
services": the service's container is attached with the alias `<application name>` (never the service name), logged as
`<container> joined timeops-network as <name>`; a failure fails the run (the containers stay up). Compose applications
are never attached: a compose file that wants it declares `timeops-network` as an `external` network. The platform
installer (`deploy/docker/install.sh`) creates it beforehand with the same name and label.

`compose` is stored only as ciphertext (purpose `docker-compose`), never logged; it reaches the host base64-encoded
inside the run's script and is written to `~/.timeops/docker/<name>/compose.yaml` (mode 600). Relative paths and
bind mounts in it resolve in that directory.

**Secrets** (`docs/superpowers/specs/2026-12-04-docker-secrets-design.md`): `${{ secrets.NAME }}` in any string value of
the compose file (not keys; `$${{` = literal `${{`) resolves from the attached groups (the last holding a name wins;
only groups without scopes for now). Each run resolves the values, writes them to `~/.timeops/docker/<name>/.timeops.env`
(mode 600; a temporary file for plans) and sends the compose file with each reference replaced by
`${TIMEOPS_SECRET_NAME}`; uninstall deletes `.timeops.env`. Values are masked in the run's lines and errors and never
stored; a value with a carriage return fails the run. A secret or group a Docker application uses cannot be deleted
(`SECRET_IN_USE`, `VARIABLE_GROUP_IN_USE`), and a group it attaches cannot get scopes (`VARIABLE_GROUP_SCOPE_EXCLUDES_APPS`).

**Variables** (`docs/api/variables.md`): `${{ vars.NAME }}` works in the same places, through the same file, as
`${TIMEOPS_VAR_NAME}`. Values are not masked, and the run detail returns them (`variables: [{ name, groupName, value }]`).
The application returns `variableRefs` and `variablesChanged`. A template's inputs refuse a variable.

**Inline configs**: Compose does not recreate a container when the `content:` of a config it uses changes. A service using
a config that holds a variable or a secret therefore gets the label `io.timeops.values-checksum` in the host's compose
file (secrets count by id and version, never by value). The saved compose file is not changed. Other edits of
`content:` are not covered.

## Environments

Spec: `docs/superpowers/specs/2026-12-09-docker-app-environments-design.md`; the environments themselves:
`docs/api/environments.md`. A Docker application picks at most one of the workspace's environments (`environmentId`
on create and update); responses carry `environment { id, name, color, protected }` (null = none).

- Placement: the environments' `docker_host` rules for the application's host apply on every save, like `cluster`
  rules for Kubernetes applications (`ENVIRONMENT_NOT_ALLOWED`; the form's default comes from
  `GET …/environments/match/docker-host?dockerHostId=`). Cluster rules never match a Docker host.
- Protected: apply and uninstall runs need `confirmEnvironment` = the environment's name (ignoring case;
  `ENVIRONMENT_CONFIRMATION_REQUIRED`), and so does `DELETE …?uninstall=true` (`confirmEnvironment` query). Plan never
  does; start / stop / restart are not runs and do not ask.
- System applications (proxy, TimeOps itself) have none: `DOCKER_APP_SYSTEM_ENVIRONMENT`.
- Deleting the environment keeps the application, without one.

## Resource limits

Spec: `docs/superpowers/specs/2026-12-08-docker-resource-limits-design.md`. Template applications only.
`limits` = `{ memoryLimitMib, cpuLimitMillicores, memoryReservationMib, memorySwapMib, cpuShares, cpuset }`, each null =
no limit / Docker's default: memory in MiB (6 to 1,048,576), CPU in thousandths of a core (10 to 256,000, a multiple of
10: `500` = 0.5 core); advanced: `memoryReservationMib` (soft limit under memory pressure, not a guaranteed amount; 6 to
1,048,576, not above the memory limit) → `deploy.resources.reservations.memory`; `memorySwapMib` (swap on top of the
memory limit: `0` = none, `-1` = unlimited, else up to 1,048,576; needs a memory limit) → `memswap_limit` = memory +
swap, or `-1`; `cpuShares` (2 to 262,144; relative weight, Docker's default 1024) → `cpu_shares`; `cpuset` (`0-3,5`,
≤ 100 characters, ranges ascending; a core the host lacks fails the apply) → `cpuset`. No swappiness: cgroup v2 hosts
discard it. The response always carries `limits` (both
null for compose applications and unlimited ones). On update, null `limits` keeps the current ones and
`{ memoryLimitMib: null, cpuLimitMillicores: null }` removes them. The rendered compose file gets
`deploy.resources.limits` (`memory: "<n>m"`, `cpus: "<cores>"`) under every service of the template; a template's own
compose may not declare `deploy.resources`. A change counts as a configuration change; the next apply recreates the
containers.

| Error | When |
|---|---|
| 400 `VALIDATION_FAILED` (`details`: `limits.memoryLimitMib` / `limits.cpuLimitMillicores` / `limits.memoryReservationMib` / `limits.memorySwapMib` / `limits.cpuShares` / `limits.cpuset`) | out of bounds, CPU not a multiple of 10, reservation above the limit, swap without a memory limit, a malformed CPU set |
| 400 `DOCKER_APP_LIMITS_TEMPLATE_ONLY` | a limit on a compose application (create or update): write `deploy.resources.limits` in its compose file |

## Templates

Spec: `docs/superpowers/specs/2026-12-04-docker-templates-design.md`. Built in: `postgres`, `mysql`, `mariadb`, `sqlserver`, `redis`, `valkey`, `dragonfly`, `mongodb`, `clickhouse`, `elasticsearch`, `qdrant`, `chroma`, `rabbitmq`, `meilisearch`, `objectstore` (each with a `connection` section; `rabbitmq` also a `web` section for its management UI, `objectstore` for its admin UI), and the apps `pgadmin`, `cloudbeaver`, `redisinsight`, `uptime-kuma`, `n8n`, `nocodb`, `umami`, `wordpress`, `teable`, `nocobase`, `grist`, `appsmith`, `databasus`, `ntfy`, `prometheus`, `grafana`, `node-exporter`, `loki`, `alloy`, `gitea`, `keycloak`, `phpmyadmin`, `ghost`, `directus`, `healthchecks`, `metabase`, `vaultwarden`, `docker-registry` (a `web` section: spec `docs/superpowers/specs/2026-12-08-docker-app-templates-design.md`). Databases added on 2026-12-08: `docs/superpowers/specs/2026-12-08-docker-database-templates-design.md`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| POST | `/api/v1/workspaces/{ws}/docker-apps/{id}/template-values/{input}/reveal` | → `DockerTemplateValueResponse { input, value }`: a secret input stored on the application; recorded in the audit log (`secret.reveal`, category `application`, details `input`) before it is returned | 404 `DOCKER_APP_NOT_FOUND` / `DOCKER_APP_TEMPLATE_VALUE_NOT_FOUND` (no stored value: not a secret input, or it references a workspace secret), 409 `DOCKER_APP_TEMPLATE_VALUES_UNREADABLE` |
| GET | `/api/v1/workspaces/{ws}/docker-templates` | `DockerTemplateResponse[] { name, title, description, version, category, icon, inputs[] { name, label, type: text \| number \| select \| secret, description, default, required, pattern, min, max, options, generate } }`, by title (the same built-in list for every workspace); `category` (`database` \| `application` \| `system`, by what the app is for: Redis is a `database`; a template file naming another one is refused; `system` templates are listed only with `?includeSystem=true`) and `icon` (a slug, e.g. `postgresql`) are picker hints, null when the template has none; `options` are a `select`'s only values, or a `text`'s suggestions (any value matching `pattern` is accepted: the databases' `version` takes any image tag, `latest` included) | — |

- Create with `template` (and `compose` null): `inputs` = name → value of the non-secret inputs (missing or empty =
  the default; an empty optional input leaves out the compose entries that use it); `secretInputs` = name → value
  (missing or empty = generated, letters and digits, the input's `generate` length). A secret input with `required`
  true has no `generate` (a value only the user has, e.g. Cloudflare Tunnel's token): missing or empty is refused
  (`is required`), never generated. Every problem comes back at once in `DOCKER_APP_TEMPLATE_INPUT_INVALID` `details`
  (`inputs.<name>`).
- Template files: a `secret` input has either `generate` (12–128, not required: empty = generated) or `required: true`
  (no `generate`: typed by the user or a reference); both, or neither, is refused when the catalog loads. A secret never
  has a `default`.
- A secret input's value is either a **reference** or a **stored value**:
  - exactly `${{ secrets.NAME }}` (the whole value, any spacing inside and around the braces, `NAME` in
    UPPER_SNAKE_CASE): the workspace secret, resolved from the attached groups like a compose file's reference
    (`DOCKER_APP_SECRET_UNKNOWN` when none holds it). The response's `templateSecrets` lists these (input → name);
  - anything else (typed or generated, ≤ 4000 bytes): stored encrypted on the application
    (`template_values_ciphertext`, never returned except by the reveal endpoint). The compose file gets
    `${TIMEOPS_INPUT_<INPUT>}`; each run writes the value to `.timeops.env` and masks it in its lines.
  - A value containing `${{` that is not exactly one reference is refused (`DOCKER_APP_TEMPLATE_INPUT_INVALID`).
  - A secret input's `pattern` applies to typed values only (MySQL: no `'` or `\`, which its image does not escape);
    a referenced workspace secret is not checked.
- Update with `inputs` re-renders the compose file from the current template version. `secretInputs`: empty keeps what
  the input had (reference or stored value), a reference switches to it, a value replaces the stored one. When the
  stored values no longer decrypt (encryption keys changed), an empty stored input is refused instead of regenerated.
- Deleting the application deletes its stored values; referenced workspace secrets stay.

## Runs

| Method | Route | Body → success | Errors |
|---|---|---|---|
| POST | `/api/v1/workspaces/{ws}/docker-apps/{id}/runs` | `StartDockerAppRunRequest { mode: plan \| apply \| uninstall, fromRunId?, confirmEnvironment? }` → `DockerAppRunResponse` (queued). `fromRunId` runs that run's compose file again; `confirmEnvironment`: the protected environment's name (ignoring case), needed for apply and uninstall | 400 `VALIDATION_FAILED` / `DOCKER_APP_NOTHING_TO_UNINSTALL` / `ENVIRONMENT_CONFIRMATION_REQUIRED` / `DOCKER_APP_RUN_OTHER_APPLICATION`, 404 `DOCKER_APP_NOT_FOUND` / `DOCKER_HOST_NOT_FOUND` / `DOCKER_APP_RUN_NOT_FOUND`, (no busy error: a run of a busy Docker host is queued and starts when the runs before it on that host have ended, and not while a provisioning run is queued or running on its server; spec `2026-12-14-docker-run-queue-design.md`) |
| GET | `/api/v1/workspaces/{ws}/docker-app-runs?page=&pageSize=&appId=&dockerHostId=&status=&mode=&sortBy=&sortDesc=` | `PagedResponse<DockerAppRunResponse>`, newest first; `dockerHostId`: runs on that host (the one keeping it busy after `DOCKER_APP_HOST_BUSY`) | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-app-runs/{id}` | `DockerAppRunDetailResponse { run, steps, changes, containers, compose, secretVersions, variableGroups }` (secret name → version / group name the run resolved); `changes`: `{ kind: container \| network \| volume \| image, name, service, action: unchanged \| start \| pull \| create \| recreate \| remove }` from `compose up --dry-run` (plan and apply; empty for uninstall) | 404 `DOCKER_APP_RUN_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-app-runs/{id}/logs?afterSeq=` | `RunLogLine[]` stored after `afterSeq` | 404 `DOCKER_APP_RUN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-app-runs/{id}/cancel` | `DockerAppRunResponse`; a running run stops its current docker command | 404 `DOCKER_APP_RUN_NOT_FOUND`, 409 `DOCKER_APP_RUN_NOT_CANCELLABLE` |

Steps: plan = Connect → Check Docker → Validate (`compose config`: services and images only) → Plan changes
(`compose up --dry-run`: what an apply would create, recreate, start or remove; nothing changes on the host) → Status;
apply = Connect → Check Docker → Validate → Plan changes → Write compose file → Pull images (`pull --ignore-buildable
--ignore-pull-failures`, then every image of the file must be on the host: an image only there, built or loaded on it,
is used with a log line `Image <name> is on this host only (not on a registry): using it.`; one neither pulled nor on
the host fails the run with its name) → Start services (`up -d --remove-orphans --wait`) → Status. "Apply this plan" = `{ mode: apply, fromRunId: <plan run> }`; uninstall = Connect → Check Docker → Stop services (`down --remove-orphans`, volumes kept) → Status. Validate
and uninstall refuse a project of the same name started from another file ("TimeOps does not take over projects it
did not start").

Live log: `/hubs/runs`, `SubscribeDocker(workspaceId, runId, afterSeq)`; lines `RunLog`, steps `RunStep`, status
`DockerAppRunStatus` (same rules as application runs, `docs/api/applications.md`).

## Proxy of a Docker host

One Traefik v3 container per host (`docs/superpowers/specs/2026-12-05-docker-domains-design.md`): a **system Docker
app** (`timeops-proxy`, `role = proxy`, hidden template) publishing 80, 443 and 443/udp, file provider only (no
`docker.sock`), Let's Encrypt HTTP-01. Its routes live in `~/.timeops/docker/timeops-proxy/dynamic/` and are written by
the route sync, never by an application run. Service: `IDockerProxyService`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/proxy` | `DockerProxyResponse { dockerHostId, state { status: not_installed \| running \| stopped \| unhealthy, appId, appName, version, checkedAt }, acmeEmail, staging, publicIpv4, publicIpv6, domainCount }` (from the proxy app's last seen containers; no SSH) | 404 `DOCKER_HOST_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/proxy` | `InstallDockerProxyRequest { acmeEmail?, staging?, version? }` (version `v3.6` default / `v3.5`; staging = Let's Encrypt staging CA) → `DockerProxyInstallResponse { appId, runId, proxy }`: creates the proxy app and starts its apply run. Checks over SSH first that 80 / 443 are free and detects the public addresses when none are set | 400 `VALIDATION_FAILED`, 404 `DOCKER_HOST_NOT_FOUND`, 409 `DOCKER_PROXY_EXISTS` (a proxy app exists) / `DOCKER_PROXY_FOREIGN` (a `timeops-proxy` project TimeOps did not start) / `DOCKER_PROXY_PORTS_TAKEN` (message names the container or process) / `DOCKER_APP_HOST_BUSY`, 502 `DOCKER_HOST_UNREACHABLE` |
| PUT | `…/docker-hosts/{hostId}/proxy/certificate-authority` | `SetDockerProxyCaRequest { staging }` (required) → `DockerProxyCaResponse { runId?, proxy }`. Same CA as today: nothing happens, `runId` null. Otherwise moves `acme/acme.json` aside on the host (kept as `acme-<UTC>.json.bak`), re-renders the proxy app with the other Let's Encrypt CA (other inputs kept) and starts its apply run: every HTTPS domain of the host requests a new certificate. Audit `docker.proxy.ca_change` | 400 `VALIDATION_FAILED` / `DOCKER_APP_TEMPLATE_INPUT_INVALID`, 404 `DOCKER_HOST_NOT_FOUND` / `DOCKER_PROXY_NOT_INSTALLED`, 409 `DOCKER_APP_HOST_BUSY` (a run is active on the host) / `DOCKER_PROXY_ACME_UNWRITABLE` (the store cannot be moved, even with `sudo -n`: the message gives the command to run), 502 `DOCKER_HOST_UNREACHABLE` |
| PUT | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/public-addresses` | `SetDockerHostAddressesRequest { publicIpv4?, publicIpv6? }` (null clears) → `DockerProxyResponse` | 400 `VALIDATION_FAILED` (not an address of its family), 404 `DOCKER_HOST_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{hostId}/public-addresses/detect` | → `DockerProxyResponse`: asks `api.ipify.org` / `api6.ipify.org` from the host (curl or wget) and stores what answered | 404 `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |

- The proxy app appears in the Docker apps list like any app (plan, apply, uninstall, logs). Creating an app from the
  `timeops-proxy` template is refused (`DOCKER_APP_TEMPLATE_UNKNOWN`); `GET docker-templates` lists it only with
  `?includeSystem=true` (pages of existing applications: the proxy app's Configuration tab).
- Deleting the proxy app while applications of the host have domains: 409 `DOCKER_PROXY_IN_USE`.
- Any successful run of the proxy app marks the host's domains pending (the route sync writes them again).
- Install creates `dynamic/` as the SSH user before the first `compose up`. If it belongs to root (Docker created the
  missing bind mount source), the route sync tries `sudo -n chown`; otherwise the domains stay pending with a
  `routeError` naming the command to run on the host.

## Domains of a Docker application

Saved at once, with an outbox message for the host in the same save, and applied within seconds by the **route sync**
([docker-route-sync.md](../docker-route-sync.md); hosts with domains still pending are retried every
`Domains:RouteSyncIntervalSeconds`, default 30): it joins the proxy to the target containers' networks (Docker API
over SSH), writes `app-<app>.yaml` and the shared `timeops.yaml` (HTTP → HTTPS redirect middleware), and removes stale
files. Saving a domain never runs or restarts the application. Service: `IDockerAppDomainService`, DNS:
`IDomainCheckService`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-apps/{appId}/domains` | `DockerDomainListResponse { domains[], services[] (compose services, the template's main one first: web, else connection), proxy (state), publicIpv4, publicIpv6, maxDomains, defaultPorts { service: port } (the port a domain saved without one targets: the template's web port, else its connection port, else the service's first container port seen in `compose ps` (published or `expose`d), else 80) }` | 404 `DOCKER_APP_NOT_FOUND` |
| POST | `…/domains` | `SaveDockerDomainRequest { hostname, path?, stripPath?, service, port?, https?, redirectToId?, hsts? }` → `DockerDomainResponse` (DNS checked once; `warnings` when the same hostname is used on another Docker host of the workspace) | 400 `VALIDATION_FAILED` (path, port 1–65535, `hsts` with `https: false`) / `DOMAIN_INVALID` (`details.hostname`: scheme, port, wildcard, IP, labels) / `DOMAIN_SERVICE_UNKNOWN` / `DOMAIN_REDIRECT_INVALID` (unknown target, chain) / `DOMAIN_PROXY_APP`, 404 `DOCKER_APP_NOT_FOUND`, 409 `DOMAIN_TAKEN` (hostname + path on this host) / `DOMAIN_LIMIT` (20 per application) |
| PUT | `…/domains/{domainId}` | same body → `DockerDomainResponse` | as POST, plus 404 `DOMAIN_NOT_FOUND`; `DOMAIN_REDIRECT_INVALID` when other domains redirect to it and it would redirect too |
| DELETE | `…/domains/{domainId}` | 204 | 404 `DOMAIN_NOT_FOUND`, 400 `DOMAIN_REDIRECT_INVALID` (other domains redirect to it) |
| POST | `…/domains/generate?test=` | → `DockerDomainResponse`: with a default base domain on the host (`docs/api/domains.md` "Base domains") and without `test=true`, `<app>.<base domain>` with HTTPS and a DNS check, `generated` false; else (no base domain, or `test=true`) `<app>-<6 chars>.<a-b-c-d>.sslip.io`, HTTP only, DNS check skipped. The template's main service (else the first) | 400 `DOMAIN_NO_PUBLIC_ADDRESS` (no base domain and no public address) / `DOMAIN_INVALID` / `DOMAIN_PROXY_APP` / `DOMAIN_SERVICE_UNKNOWN`, 409 `DOMAIN_LIMIT` / `DOMAIN_TAKEN` (`<app>.<base domain>` already routed on the host) |
| POST | `…/domains/sync` | → `DockerDomainListResponse`: every domain pending again | 404 `DOCKER_APP_NOT_FOUND` |
| POST | `…/domains/check` | → `DockerDomainListResponse`: DNS of every domain checked again | 404 `DOCKER_APP_NOT_FOUND` |
| POST | `…/domains/{domainId}/check` | → `DockerDomainResponse` | 404 `DOMAIN_NOT_FOUND` |
| GET | `…/domains/dns-entries` | `DnsEntriesResponse { records[] { type: A \| AAAA, name, value }, bind (zone lines, TTL 300), hint }`: records still to create (domains whose DNS is not `ok`, generated ones excluded); `hint` when the host has no public address | 404 `DOCKER_APP_NOT_FOUND` |

`DockerDomainResponse { id, hostname, path, stripPath, service, port, https, redirectToId, generated, routeStatus,
routeError, routeSyncedAt, dnsStatus, dnsAddresses, dnsCheckedAt, certStatus, certNotAfter, createdAt, warnings, certIssuer,
certError, certHint, certCheckedAt, hsts, certRenewBy, certRenewalOverdue }`:

- `hsts`: browsers are told to use HTTPS only for the hostname (`Strict-Transport-Security: max-age=31536000`, no
  `includeSubDomains`, no `preload`), added by a `headers` middleware on the HTTPS router. Off by default and whenever
  `https` is off. Browsers that saw it keep HTTPS for a year, even if HTTPS is turned off later.
- `routeStatus`: `pending` (the sync has not written it yet), `active`, `failed` (`routeError`: e.g. the service has no
  running container, or it uses the host network), `waiting_proxy` (no proxy, or not running), `inactive` (the
  application is not deployed; an uninstall marks its domains pending and the sync records them inactive and removes
  the route file). An SSH failure keeps `pending` with `routeError` and is retried.
- `dnsStatus`: `ok`, `mismatch` (points elsewhere), `missing`, `proxied` (Cloudflare proxy range: cannot be checked),
  `skipped` (sslip.io), `not_checked`. A warning only: saving never needs DNS.
- `certStatus` (what the proxy serves, from a TLS handshake with SNI through an SSH forward to the host's 443; spec
  `2026-12-06-certificates-design.md` C1): `none` (HTTP only), `pending` (the proxy still serves its default
  certificate), `issued`, `staging` (Let's Encrypt staging CA: not trusted by browsers), `failed` (expired, or still
  pending after `Domains:CertificateIssueTimeoutMinutes`, default 10: `certError` holds the proxy's last ACME log line
  for the hostname), `not_checked` (not probed yet, or the host / proxy was unreachable: the last known status is kept
  and only `certError` / `certCheckedAt` change). `certIssuer` and `certNotAfter` come from the served certificate.
  `certHint`: what to do (DNS, CAA, port 80 / CDN proxy, rate limit, staging, renewal overdue), null when nothing is to do.
- Renewal (spec `2026-12-06-certificates-design.md` "Renewal overdue"): the proxy renews a certificate by itself 30
  days before it ends (a third of its lifetime for shorter certificates) and retries daily. `certRenewBy` = that moment
  plus `Domains:CertificateRenewalGraceDays` (default 3), for issued and staging certificates; null otherwise.
  `certRenewalOverdue` = the same certificate is still served after `certRenewBy`: the status stays `issued` /
  `staging`, `certError` holds the proxy's last ACME log line for the hostname (or a note that it logged none) and
  `certHint` names the cause. A successful renewal moves `certRenewBy` and clears both on the next check.
- Certificates are checked after each route sync, by `…/domains/check` and `…/domains/{domainId}/check` (DNS first,
  then the certificate of active HTTPS domains), and by a background worker (`Domains:CertificateCheckIntervalSeconds`,
  default 30): pending ones every round, `not_checked` ones every 5 minutes, the others once a day. Nothing is
  installed on the host and no key is read.
- Audit: `docker.domain.create` / `.update` / `.delete`, `docker.proxy.install`, `docker.proxy.ca_change`.

## Instance domain

A domain for TimeOps itself through the proxy of the Docker host it runs on (Settings → Instance domain; spec
`2026-12-07-instance-domain-design.md`). TimeOps is the hidden system application `timeops` (role `instance`) of that
host: `deploy/docker/install.sh` runs it as the compose project `timeops` (service and container `timeops`, port 8080),
so its one domain is an ordinary Docker domain (route sync, DNS check, certificate). Policy `SystemAdmin`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/instance-domain` | `InstanceDomainResponse { targets, target, appId, domain }`: `targets` = the Docker hosts whose proxy is installed (`InstanceDomainTargetResponse { kind, id, name, publicIpv4, publicIpv6 }`), `target` = the host of the current domain, `domain` = a `DockerDomainResponse` (route, DNS, certificate) or null. Stored state only, no SSH | 403 |
| PUT | `/api/v1/workspaces/{ws}/instance-domain` | `SetInstanceDomainRequest { targetKind: docker_host \| cluster, targetId, hostname, https? (default true), hsts? }` → `InstanceDomainResponse`. Checks over SSH that the container `timeops` of the compose project `timeops` runs on the host; creates the `timeops` application when missing (on another host: that one is removed first), then creates or replaces its one domain (service `timeops`, port 8080, path `/`) | 400 `VALIDATION_FAILED` / `INSTANCE_DOMAIN_CLUSTER_UNSUPPORTED` (clusters later) / `DOMAIN_INVALID`, 403, 404 `DOCKER_HOST_NOT_FOUND`, 409 `INSTANCE_DOMAIN_NO_PROXY` (no proxy installed on the host) / `INSTANCE_DOMAIN_NOT_HERE` (TimeOps does not run there) / `DOMAIN_TAKEN` / `DOCKER_APP_NAME_TAKEN` (a user application `timeops` from before the name was reserved), 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/instance-domain` | 204: deletes the `timeops` application and its domain (the route sync removes the route). TimeOps stays reachable on its port | 403, 404 `INSTANCE_DOMAIN_NOT_FOUND` |

The `timeops` application is hidden from the Docker apps list; its domain shows on Infrastructure → Domains. Update,
delete and runs of it answer 409 `DOCKER_APP_SYSTEM`, and so do its Domains routes for a second domain, Generate, or a
route other than service `timeops`, port 8080, path `/` (hostname, HTTPS and HSTS may change); refresh works. A refused
move (e.g. `DOMAIN_INVALID`) keeps the current domain: the old application is removed only after the new one is saved. Creating a user application named `timeops` answers
400 `DOCKER_APP_NAME_RESERVED`.

**Text fields** (SEC-54): a Docker host's `name` (create) hold no control, invisible or text-direction character (`U+202E`, zero-width,
NUL; line breaks and tabs only in descriptions); else 400 `VALIDATION_FAILED` with the field.
