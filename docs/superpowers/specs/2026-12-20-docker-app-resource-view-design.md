# Docker application resource view (design)

Date: 2026-12-20. Status: approved 2026-12-20.

## Intent

Cluster applications show their objects as a tree with a health per object (`AppResourceTreeView`). Docker applications
show only a flat container table. The goal is the same kind of view for Docker applications: what the application is
made of, how the parts connect, and where it is failing, with CPU and memory per container.

It must work the same for **every** Docker application, whether it was created from a template or from a pasted compose
file. Both are the same thing on the host: a template is rendered into a compose file (`DockerApp.ComposeCiphertext`) and
deployed as the compose project `DockerApp.ComposeProject`. So every read in this design goes by the compose project
(label `com.docker.compose.project`, `DockerLabels.ComposeProject`) and never looks at `DockerApp.Template`.

The page must not call the host on every view: it reads a snapshot stored in the database, and live CPU / memory go
through a short cache.

## Goals

- An **Overview** tab, first and default, on the Docker application page: summary cards, then a resource tree grouped **service → containers**, with the project's networks,
  volumes and domains attached to the service that uses them.
- Per container: state, health check status, **restart count**, **exit code** (when not running), started / finished
  time (uptime), image (tag and image id), ports, networks, mounts.
- Per running container: **CPU %** and **memory used / limit**, refreshed while the page is open.
- The structure comes from the **stored snapshot** (`docker_applications.containers_json`, `containers_at`), shown with
  "checked … ago" and the existing Refresh button. Opening the page never opens SSH for the structure.
- Works for template and compose applications alike, and for system applications (proxy) read-only.

## Non-goals

- A graph view (the cluster page has tree and graph; Docker gets the tree only for now).
- Stats history or charts over time (only the current value).
- Changing how health is classified (`DockerAppHealth` stays as it is; restart count does not make an application
  degraded in this change).
- Network / block I/O stats (CPU and memory only).
- Events stream (`/events`) or push from the host.

## Anti-goals

- No agent on the host, no exporter, nothing installed: everything is pulled over SSH (AGENTS.md "Agentless").
- No SSH call per page view for the structure, and no SSH call per container for stats on every poll.
- Never read a container's environment, command, entrypoint, arguments or health-check log (`.claude/rules/docker.md`:
  the inspect records do not even have those properties).
- No new table and no schema migration if the JSON column can carry it (see Decisions).

## Constraints

- `TimeOps.Docker` stays dependency-free and reaches the host only through `IDockerShell` / the `dial-stdio` Docker API
  session (`DockerApiSession`). Stats go through the Docker API (`GET /containers/{id}/stats`), as the rule file already
  plans ("later stats / events").
- Host-level reads live in host-level services; application pages call them with their containers' names
  (`.claude/rules/docker.md` "Two levels of services"). Stats is a host-level read: it belongs to
  `IDockerContainerService`, not to `IDockerAppService`.
- Containers are addressed only as a validated `ContainerRef` in the URL path.
- Runs and coordination are decided in the DB (`.claude/rules/jobs.md`). The stats cache is a display cache only: it
  decides nothing, and losing it (restart, another replica) only costs one extra read.
- Keep the impact on existing code small: extend `RefreshAsync` and the run's container read, do not replace them.
- Tests first (AGENTS.md "Tests first").

## Approaches

| | What | Trade-off |
|---|---|---|
| **A. Richer snapshot in the DB** (picked) | Extend the stored container snapshot with the inspect details; the page reads only the DB; refreshed by runs, Refresh and `DockerAppHealthWorker` (default every 5 min). | Survives restarts, the same on every replica, follows "DB is the source of truth". Data can be up to one worker interval old (shown as "checked … ago"). |
| B. In-memory cache, TTL ~30 s | Read the host on view, cache in the process. | No schema work, but per replica, lost on restart, first view always hits SSH; against the repo's direction. |
| C. A + short memory cache for CPU / memory | A for the structure; stats read live while the page is open, cached ~15 s. | Stats change every second, so they are not worth storing. |

The user picked **A with CPU / memory**, which is A for the structure plus the stats part of C.

## Decisions

### Snapshot (structure)

1. **Where**: the existing `ContainersJson` column. Its records gain fields; no new column and no migration. Old rows
   deserialize with the new fields missing (null / 0) until the next refresh. `docs/database.md` needs no ERD change, but
   its description of `containers_json` is updated.
2. **New fields per container** (from `ContainerDetails`, which `DockerClient.Inspect.cs` already reads): `Id`,
   `ImageId`, `RestartCount`, `ExitCode`, `StartedAt`, `FinishedAt`, `Mounts` (type, volume name or source, destination,
   read-only). Kept from `compose ps`: service, name, image, state, health, status, ports, networks.
3. **How it is read**: after the existing `compose ps` in `RefreshAsync` (and in the run's final read), open one Docker API
   session on the same host session and inspect each container of the project, one after another (an inspect is a few
   KiB). One SSH connection; the existing `compose ps` and the health classification stay unchanged.
4. **If the inspect step fails** but `compose ps` worked: store the `compose ps` result without the details and keep the
   health report as today. The view shows the missing fields as "—". The Refresh does not fail because of it.
5. **Size limit** (decided by the user 2026-12-20): the column holds `DockerApp.ContainersJsonMaxLength` (32,000)
   characters, and `DockerMappings.WriteContainers` today drops containers from the end when the JSON is longer. With
   the new fields, a project of a few dozen containers would lose containers from the tree, from the stats request, and
   from the domain port check (`DockerAppDomainService`) and `DockerProxyLocator`, which read the same JSON. So when the
   JSON is too long, **the new details are dropped first** (mounts, ids, times; every container keeps the fields it has
   today), and containers are dropped only if it still does not fit. No migration. The view shows dropped details as "—".
   The same rule applies to `DockerAppRun.ContainersJson` (same limit, same mapping). Tests cover both steps.
6. **Networks** come from the containers' networks; **volumes** from their mounts (named volumes of the project). Sizes
   stay in the existing Volumes tab (read on demand, `IDockerVolumeService`), not in the snapshot.
7. **Domains** come from `docker_application_domains` (`DockerAppDomain.Service`, `Hostname`, `Port`, route / cert
   status), already in the DB, joined to the service by name.

### Stats (CPU / memory)

8. **Service**: `IDockerContainerService.StatsAsync(workspaceId, hostId, IReadOnlyList<ContainerRef>)` returns per
   container: CPU % (computed from `cpu_stats` and `precpu_stats` as `docker stats` does), memory used (usage minus
   cache, as `docker stats` does), memory limit, read time. Only running containers are asked.
9. **Endpoint**: `GET .../docker-apps/{appId}/stats` under the same workspace route group as the other Docker application
   endpoints (`WorkspaceGroup`). It takes the containers from the stored snapshot (never from the request) and calls the
   host-level service. *Builder's call, made in review:* it requires `RequireMember()`, like Refresh, because both make
   TimeOps open SSH to the host; reading the application itself needs only workspace access.
10. **Cache** (changed 2026-12-20 by the user: no in-process cache of our own, no clock): `ICacheService` from the new
   `Core/TimeOps.Caching` (HybridCache; memory by default, memory + Redis when the host sets `Cache:Provider = redis`).
   One entry per host and container set, keyed by container id, falling back to the name for rows stored before this
   change (no id yet, until the next refresh), **TTL 15 s**. A request inside the TTL never touches the host; concurrent
   requests share one read (single flight); a failed read caches nothing. Two viewers share one read per replica, or
   across replicas with Redis.
11. **Polling**: the frontend polls every 15 s, only while the Overview tab is visible (TanStack Query
    `refetchInterval`, paused when the tab is hidden).
12. **One SSH connection per read**: all containers of one request over the same SSH connection.
    `GET /containers/{id}/stats?stream=false` takes about one second per container (Docker waits for a second sample), so
    the builder may use a few `dial-stdio` channels in parallel on that one connection (bounded, e.g. 4).
    Target: an application with 10 running containers answers in about 3 s or less on a cold cache.
13. **Failure**: host unreachable answers 502 (`DOCKER_HOST_UNREACHABLE`, like Refresh), shown as "stats unavailable"
    next to the tree. The structure from the snapshot stays visible.

### UI

14. An **Overview** tab, **first and the default** (decided by the user 2026-12-20): tabs become Overview · Containers ·
    Domains · Logs · Exec · Volumes · Configuration · Runs; a page opened without `?tab=` shows Overview. **Containers
    stays** as it is (its table and its start / stop / restart actions; decided by the user): both tabs read the same
    application query (TanStack Query cache), so keeping it costs no extra request. Overview is for reading: its
    container rows carry no start / stop / restart.
    - **Summary cards** (one row), all from data already in the DB except Usage:
      - Health: state and reason message (e.g. "db (…-db-1): exited, Exited (1)"), "checked … ago", Refresh (the
        existing refresh call).
      - Usage: CPU and memory summed over the running containers (the stats endpoint); "stats unavailable" on failure.
      - Domains: count of the application's domains and the worst route / certificate status, linking to Domains.
      - Deploy: revision, applied … ago, "needs apply" (`NeedsApply`) or up to date, last run linking to it.
    - **Resource tree** under the cards. Sketch:

```
grafana                                   ● Healthy        checked 2 min ago  [Refresh]
├─ service grafana                        1/1 running      grafana.example.com → :3000 (HTTPS ✓)
│   └─ container grafana-x7k2-grafana-1   ● healthy · up 3 d · restarts 0
│        grafana/grafana:13.3.3 (sha256:ab12…)   CPU 2.1 %   RAM 182 MiB / 1 GiB
│        ports 3000/tcp · networks grafana-x7k2_default · volume grafana-x7k2_data → /var/lib/grafana
├─ network grafana-x7k2_default
└─ volume  grafana-x7k2_data
```

14a. **Topology and Tree view** (decided by the user 2026-12-20, like the cluster application page): **no summary cards**
    (the user removed them after seeing the graph: it shows health and usage); the tab fills the window with a toolbar
    (filter, "Stats unavailable", Refresh) and a **Topology / Tree view** switch kept in the
    URL (`?view=graph|tree`, default graph). Topology is a left-to-right graph application → services → containers,
    with networks and named volumes under every container that uses them and domains under the service they route to;
    cards with a kind icon, health icon and chips (running / total, CPU, RAM, exit code). Cards open a
    details panel (14b). **No change to the cluster page** (the user's rule): the
    canvas parts that do not depend on a runtime are new shared components (`components/shared/resource-graph/`,
    `lib/resource-graph.ts`) used by Docker only for now; moving the cluster page onto them is a later, separate
    change that first adds tests of the cluster page as it is.
14b. **One wide panel for every kind** (decided by the user 2026-12-20): container (snapshot + the host's container
    detail, Logs, Shell), service (totals, links, Logs of one container at a time), domain, volume (size only when
    asked), network; none for the application, whose details are the page. Frontend only, over the existing endpoints.
    Read-only: start / stop / restart and deleting stay on their tabs. Shell opens only on Connect, as on Exec. Merging
    the logs of several containers is left for later.
15. Status words and icons reuse `ContainerStateText` / `AppStateText` (`components/docker/docker-app-status.tsx`).
    The row layout follows the cluster tree (`AppResourceTreeView`). Row links: Logs and Shell open the panel (14b)
    for that container and follow exactly the rules those tabs have today (permission, system applications). This
    change adds no new access.
16. A container that is not running shows its exit code and "finished … ago" in place of CPU / memory.

## Docs to update in the same change

- `.claude/rules/docker.md`: the snapshot's new fields, stats through the Docker API with the 15 s display cache.
- `AGENTS.md`, `.claude/rules/backend.md` "Cache", `docs/releases.md`: the cache project and its host setting.
- `docs/api/docker.md`: the stats endpoint and the new container fields.
- `docs/database.md`: the description of `containers_json`.
- `docs/user-guide/`: the Docker application page (the Overview tab).

## Left to the builder

- Record names and where the snapshot mapping lives (`DockerMappings.WriteContainers` is the current one).
- Whether the run's final container read and `RefreshAsync` share one helper for "ps + inspect".
- The exact parallelism for stats (within one SSH connection).
- How the tree groups a scaled service (several containers under one service) visually.
- Test layout: engine tests for the stats parsing and CPU % calculation, integration tests for the endpoint (snapshot
  names only, permission, cache hit without a host call), frontend tests for the tree from a snapshot with and without
  the new fields.
