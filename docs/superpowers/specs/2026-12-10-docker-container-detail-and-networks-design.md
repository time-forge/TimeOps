# Docker host pages: container detail, networks

Status: built (2026-12-10). Builds on `2026-12-08-docker-host-pages-design.md` (host menu, container list, actions) and
`2026-12-08-docker-shared-network-design.md` (`timeops-network`). Covers the roadmap's "later: logs and exec from the
host pages, Networks" and part of "container inspect".

## Problem

Logs and Exec exist only on a Docker application's page, so a container that belongs to no application (another
compose project, a hand-started container, the proxy) cannot be looked into from TimeOps, and even an app's container
means leaving the host pages. The host list of containers shows one line per container and nothing more: no mounts, no
networks, no health, no restart policy. Networks are not shown at all, although TimeOps creates `timeops-network` and
the proxy joins every routed app's networks: when a route breaks, people need to see which container sits on which
network.

## Goals

- Click a container on `/docker-hosts/$hostId/containers` → a detail page with tabs **Overview**, **Logs**, **Exec**,
  for **any** container of the host, reusing the existing log viewer and terminal.
- The same actions as the list (Start / Restart / Stop / Delete, same confirmations, TimeOps itself protected).
- A read-only **Networks** page in the host menu: each network, who manages it, and the containers attached.

## Non-goals

- **Environment variables are never read or shown** (decided 2026-12-10): `docker inspect` returns them in plain text and
  TimeOps' resolved secrets are among them. Whoever needs them opens Exec and runs `env`.
- Stats (CPU / memory), events, a container's filesystem diff: later.
- Creating, deleting, connecting or disconnecting networks; network prune: later.
- Bulk selection, image pull, a host overview page: unchanged roadmap items.
- Moving anything off the Docker app page: its Logs / Exec tabs stay as they are.

## Anti-goals

- A detail page that leaks a secret: no env, no command line / entrypoint / args (passwords are often passed as
  `--password=…`), no health check output text (a probe's output can echo anything). See "Overview" below.
- A second read path for an app's containers: the detail page calls the same host-level `IDockerContainerService`.

## Approaches

| Option | What | Trade-off |
|---|---|---|
| A | Detail page with Logs + Exec + actions only | Frontend only, but the page holds nothing the list and the app page do not already show |
| **B (picked)** | A + an **Overview** tab from a new inspect read (no env) | One new endpoint; the page is worth opening (mounts, networks, health, restart policy, limits) |
| C | B + live Stats | A streaming / polling stats read per container; larger, and not what people asked for now |

Picked B by the user (2026-12-10), with read-only Networks added.

## Design

### Routes

- `/docker-hosts/$hostId/containers` (the current file moves to `containers/index.tsx`, unchanged behaviour) and
  `/docker-hosts/$hostId/containers/$container?tab=overview|logs|exec` (`$container` = the container **name**, as in
  every existing container endpoint; default tab `overview`).
- `/docker-hosts/$hostId/networks`; the host sidebar menu becomes Containers / Images / Volumes / **Networks**.

### Containers list changes

- The name cell becomes a link to the detail page.
- The row menu adds **Logs** and **Exec** (Exec disabled for a stopped container), opening the detail page on that tab,
  above the existing Start / Restart / Stop / Delete.

### Detail page

- Header card (detail-page layout like the app page, `StickyTop`): back to Containers, name, state badge + status,
  `ManagedByBadge` (an app links to its page), image, created / started. Actions: Start (stopped) or Restart / Stop
  (running), Delete — the **same** confirmations and texts as the list. The confirm + run logic moves out of
  `containers.tsx` into a shared component / hook used by both pages (no copy). TimeOps itself: the note and every
  action disabled, as on the list. After Delete: back to the list.
- Live / Paused + Refresh like the list (15 s, `DOCKER_HOST_POLL_MS`, the same UI store flag) for the header and Overview.
- **Overview**: cards / key-value sections:
  - General: id (short + copy), image + image id, state, status, exit code (when exited), restart count, created,
    started, finished, restart policy (+ max retries), health status + failing streak (no probe output), compose project
    and service.
  - Limits: memory and CPU limits when set ("No limit" otherwise).
  - Ports: host ip:port → container port / protocol.
  - Mounts: type (volume / bind / tmpfs), source (volume name or host path, copy), destination, read-only badge; a
    volume links to the host's Volumes page.
  - Networks: name (link to the Networks page), IP address, aliases.
  - Labels: key / value table, collapsed by default (long list).
- **Logs**: `DockerContainerLogs` for this container (Live off for a stopped container, as today).
- **Exec**: Connect / Disconnect then `DockerContainerShell` filling the rest of the window — the same behaviour as the app
  page's Exec tab (no shell opens until Connect); disabled with a note for a stopped container.
- Container gone (404): the page says so with a link back to the list (deleted elsewhere, or recreated under another name).

### Api

| Method | Route | Result |
|---|---|---|
| GET | `/docker-hosts/{hostId}/containers/{container}` | `DockerContainerDetailResponse` (below) · 400 bad name · 404 host / container · 502 unreachable |
| GET | `/docker-hosts/{hostId}/networks` | `DockerHostNetworkListResponse { items: [...] }` · 404 · 502 |

`DockerContainerDetailResponse`: `id, name, image, imageId, state, status, exitCode?, restartCount, createdAt?,
startedAt?, finishedAt?, restartPolicy { name, maximumRetryCount }, health? { status, failingStreak }, memoryLimitBytes?,
nanoCpus?, ports[], mounts[{ type, name?, source, destination, readOnly }], networks[{ name, ipAddress?, aliases[] }],
labels{}, project?, service?, managedBy`.

`DockerHostNetworkResponse`: `id, name, driver, scope, internal, createdAt?, subnets[], managedBy, containers[{ name,
ipAddress? }]`, where `managedBy` reuses `DockerManagedBy` with one more kind for Docker's built-in networks (`bridge`,
`host`, `none`) and TimeOps-owned networks (`io.timeops.owner=timeops`, e.g. `timeops-network`) shown as TimeOps;
compose networks go through `DockerOwnership.ManagedBy` by their compose project label.

### Backend

- `TimeOps.Docker` (`DockerApiSession`): `InspectContainerAsync(container)` → `GET /containers/{name}/json`; the private
  body record **has no `Env`, `Cmd`, `Entrypoint`, `Args` property**, so those values are never even deserialized.
  404 → not found result. `ListNetworksAsync()` → `GET /networks`; attachments come from the container list
  (`/containers/json` carries `NetworkSettings.Networks` per container), extended to read that field — two calls, not one
  per network.
- Application: `IDockerContainerService.GetAsync(workspaceId, hostId, request)` (+ validator: `ContainerRef`);
  new `IDockerNetworkService.ListAsync(workspaceId, hostId)`. Errors from the existing catalogs (`DockerHostErrors`,
  `DockerContainerErrors.NotFound`). Reads: not audited (like list and logs).
- Api: `GET` on `DockerContainerEndpoints.ByName` (operation `GetDockerContainer`), new `DockerNetworkEndpoints`.
- No database change.

### Networks page

`ListPage` like Images: header with count, Refresh (no polling: networks rarely change), search by name / container.
Columns: name (+ short id), Managed by, driver, scope (+ internal badge), subnet(s), containers (each a link to its detail
page, with its IP), created. A short note under the header that the page is read-only.

## Tests

- Docker client: inspect body parsing — a daemon body **with** `Env` / `Cmd` produces a result and a serialized response
  holding none of their values; health / restart policy / mounts / networks mapping; 404. Networks list + attachments
  join; built-in and TimeOps-owned ownership.
- Service: host not found, unreachable, container not found, invalid name.
- Endpoint integration tests on both providers as for the existing container endpoints.
- Frontend: lint, typecheck, build; OpenAPI types regenerated.

## Docs

`docs/ui.md` (host pages row: container link + row Logs / Exec, the detail page, Networks), `docs/roadmap.md` (host pages
row: logs / exec / Networks / inspect built), `docs/user-guide/docker-apps.md` (host pages section).

## Left to the builder

Settled while building: built-in networks are a new `DockerManagedKind.Docker`; a TimeOps-owned network reuses
`Instance` (shown as TimeOps), so `ManagedByBadge` serves networks too.
