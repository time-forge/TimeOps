# Docker host overview: disk use, daemon facts, manual cleanup

Status: built (2026-12-10). Builds on `2026-12-08-docker-host-pages-design.md` (host menu, images prune),
`2026-12-10-docker-network-cleanup-design.md` (remove unused networks, address pools) and the server monitoring worker
(`Server.LatestMetrics`, filesystems).

## Problem

People open a Docker host mostly when something is wrong, and the usual cause is a full disk. Today the host pages list
containers, images, volumes and networks one by one: nothing says how much of the disk Docker takes, which kind of
object takes it, how much could be freed, or how much the server has left. Build cache cannot be removed at all.

## Goals

- A host's first page, **Overview**: the disk holding Docker's data (total, used, free), how much of it Docker uses by
  kind (images, containers, volumes, build cache) and how much each could free.
- Daemon facts at a glance: Docker version, containers running / stopped, images, OS, kernel, storage driver, data
  directory, address pools.
- Manual cleanup from the same page: remove unused images, unused networks (existing endpoints) and **build cache**
  (new).

## Non-goals

- Scheduled / automatic cleanup (a later spec; kept-by-default like this page's actions).
- Removing stopped containers in bulk: it would remove a stopped TimeOps application's containers too.
- Removing unused volumes in bulk: they hold data; volumes stay deleted one by one on the Volumes page.
- Live charts (CPU, memory over time): server monitoring already has them; the page links to the server.

## Anti-goals

- A slow page: `docker system df` measures every volume, which can take minutes on large volumes. The overview must
  answer in about the time of the other host pages.
- A second disk reader: the server's filesystems are already sampled by the monitoring worker; no extra `df` over SSH.

## Approaches

| Option | What | Trade-off |
|---|---|---|
| Server disk via SSH `df` on each open | Always fresh | One more SSH command per open; duplicates the monitoring worker |
| **Server disk from the latest monitoring sample (picked)** | `Server.LatestMetrics.Filesystems`, the filesystem holding `DockerRootDir` | Up to one sampling interval old (shown as "sampled N ago"); no new remote command |

| Option | What | Trade-off |
|---|---|---|
| `/system/df` with everything | One call | Measures volumes: slow on big hosts |
| **`/system/df` without volumes, volume sizes on demand (picked)** | `?type=image&type=container&type=build-cache`; "Measure volumes" adds `type=volume` (as the Volumes tab's Show sizes) | Volumes show a count and "not measured" until asked |

## Design

### Route and menu

- `/docker-hosts/$hostId/overview`, the **first** entry of the host menu (Overview / Containers / Images / Volumes /
  Networks). `/docker-hosts/$hostId` redirects to it; the Docker hosts list links to it.
- Read on open and Refresh only (no Live polling).

### Api

| Method | Route | Result |
|---|---|---|
| GET | `…/docker-hosts/{hostId}/overview?volumes=` | `DockerHostOverviewResponse` (below) · 404 · 502 |
| POST | `…/docker-hosts/{hostId}/build-cache/prune` | `{ deleted, reclaimedBytes }` · 404 · 409 host busy · 502 |

`DockerHostOverviewResponse`:

- `serverId` (the page links to the server).
- `daemon`: `version`, `os`, `kernel`, `storageDriver`, `dataRoot` (`DockerRootDir`), `cpus`,
  `memoryBytes`, `containersRunning`, `containersPaused`, `containersStopped`, `images`.
- `addressPools`: the same record as the Networks page (`DockerAddressPoolsResponse`), null when unreadable.
- `usage`: one entry per kind `images | containers | volumes | build_cache`: `count`, `active` (in use), `sizeBytes`,
  `reclaimableBytes`; volumes `sizeBytes` / `reclaimableBytes` null unless `?volumes=true`.
- `disk`: the server filesystem holding `dataRoot` (longest mount point that is a prefix of it, `/` at worst):
  `mountPoint`, `totalBytes`, `usedBytes`, `sampledAt`; null when the server has no sample yet.

Reclaimable, as Docker's own `system df` computes it:

- images: total size minus the size of images used by a container (running or stopped);
- containers: writable-layer size of stopped containers;
- volumes: size of volumes no container uses;
- build cache: size of entries not in use.

### Build cache prune

`POST /build/prune?all=true` (every unused entry, not only dangling: what "reclaimable" counted). Refused while an
application run is active on the host (`DOCKER_APP_HOST_BUSY`: a run may be building). Audited
`docker.build_cache.prune` (target `DockerHost/<hostId>`, details: deleted, reclaimedBytes). Service: a new
`IDockerHostOverviewService` (overview + build cache prune); images and networks keep their own services.

### Page

- **Disk** card: a bar for the filesystem holding Docker's data, "41 GB of 50 GB used, 9 GB free" (amber from 80 %,
  red from 90 %), split into "Docker" (sum of the kinds) and "Other" (the rest); "sampled 3 min ago" with a link to the
  server. No sample yet: "No disk sample yet" and the Docker figures alone.
- **Docker usage**: four rows (Images, Containers, Volumes, Build cache): count (active), size, reclaimable, and the
  action of the row: Images → **Remove unused images** (existing confirm), Build cache → **Prune build cache**
  (confirm), Volumes → **Measure** (then a link to the Volumes page; never a bulk delete), Containers → a link to the
  Containers page (no bulk action). Networks are not a usage row (they take no disk): the Daemon card shows the
  address pools with **Remove unused networks** next to it when any network is unused.
- **Daemon** card: the facts above; the address pools line (same wording and warning as the Networks page).
- Header: Refresh; the page title is the host's name.

## Tests

Overview: usage per kind and reclaimable from a fake `/system/df` (with and without volumes), daemon facts from
`/info`, the disk chosen by longest mount prefix (`/` vs `/var/lib/docker`), no sample → null, info unreadable →
→ 502; build cache prune: deletes and audits, host busy, other workspace; `/docker-hosts/$hostId`
redirects to Overview (frontend build only).

## Built differently

- No `apiVersion`: `/info` does not carry it (it would need one more call to `/version`).
- The volume count when sizes are not measured comes from `GET /volumes` (cheap), `active` is then 0.
- Info unreadable fails the overview (502): the daemon's facts are the page. Only the address pools (the network
  list) are optional.

## Left to the builder

Card layout and wording; how a daemon too old for `type=` filters is handled (it ignores them and measures volumes:
acceptable, the page is only slower).
