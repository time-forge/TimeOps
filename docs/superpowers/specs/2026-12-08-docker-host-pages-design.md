# Docker host pages: containers, images, volumes; app start, stop, restart

Status: built (2026-12-08). Builds on `2026-12-08-docker-volumes-tab-design.md` (volume service, Docker API reads) and
`2026-12-05-docker-container-exec-design.md` (Docker API over SSH).

## Problem

A Docker host shows only on the hosts list. People who know Docker want to look into a host the way they look into a
cluster: every container, image and volume, not only TimeOps' applications. They want to start, stop, restart and
delete them, and to clean up images. Application pages need Start, Stop and Restart too. Today the only actions are
Plan, Apply and Uninstall.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Where | A host page `/docker-hosts/$hostId/…` with **its own sidebar menu** (like a cluster): **Containers**, **Images**, **Volumes**. Clicking a host in the list opens Containers | The cluster model people know; Networks and more pages can join the menu later |
| Source | Read from the daemon on demand through the Docker API over SSH (`dial-stdio`), nothing stored, no agent; read on open, on Refresh and every 15 s while the page is open and Live is on | Same model as the Volumes tab and container logs |
| Service level | Host-level services: `IDockerContainerService` (list, start / stop / restart, delete, logs), `IDockerImageService` (list, delete, prune), `IDockerVolumeService` (list host-wide or by project, delete). Application pages call them with their containers' names | `.claude/rules/docker.md` "two levels of services": an application never gets a second read path |
| Managed by | Every container, image and volume says who owns it: **App** (link; compose project = a Docker application's name on that host in this workspace), **Proxy**, **TimeOps** (the instance, project `timeops`), **Other project** (compose, not TimeOps'), or nothing. Images: the containers using them | People must know what they are about to touch |
| Delete | Allowed for anything, type-to-confirm with the name, **the person is responsible**. The dialog says what happens when it belongs to an application ("the app shows Degraded until the next apply"), the proxy ("every domain of this host stops") or another project | Matches Docker's own CLI; TimeOps informs instead of forbidding |
| One exception | **TimeOps itself is protected**: its container cannot be stopped, restarted or deleted, and its volumes cannot be deleted (409 `DOCKER_CONTAINER_PROTECTED` / `DOCKER_VOLUME_NOT_DELETABLE`) | Its volume holds TimeOps' database; stopping it ends the session that asked |
| Volume guard | Changed from the Volumes tab spec: any volume no container uses may be deleted (Docker refuses one in use: 409), except TimeOps' own. The application's tab shows the same rule | One rule for both pages; the responsibility model above |
| Active runs | A container of an application that has a queued or running run cannot be started, stopped, restarted or deleted (409 `DOCKER_APP_RUN_ACTIVE`) | The run is changing it right now |
| Container actions | `POST …/containers/actions { action: start \| stop \| restart, containers: [names, in order] }`, run one by one in that order; stop and restart give the process 10 s before Docker kills it. Already in the asked state is fine. Each container acted on is audited (`docker.container.start` / `stop` / `restart`) | One endpoint for one container (host page) and for an ordered list (an application) |
| Delete a container | `DELETE …/containers/{name}`: removes it, running or not (Docker `force`); its named volumes stay. Audited `docker.container.delete` | Volumes hold data; they are deleted on their own page |
| Images | List: tags (or "untagged"), short id, size, created, the containers using it. Delete by id (`sha256:…`): refused by Docker while a container uses it (409 `DOCKER_IMAGE_IN_USE`, names them). **Remove unused images**: Docker's prune of every image no container uses; the reclaimed space is reported. Both audited (`docker.image.delete`, `docker.image.prune`) | Disk space is the usual reason to open this page |
| Application Start / Stop / Restart | Buttons on the application page (`POST …/docker-apps/{id}/start` \| `stop` \| `restart`): the application's containers in **dependency order** (`depends_on` in its compose file: start dependencies first, stop them last; restart = stop all, then start all), through the host-level container service, then the containers are read again (health recorded). Not runs: no log, no host lock; refused while the application has an active run, and for the system applications (`DOCKER_APP_SYSTEM`). The Containers tab gets the same three actions per container | Reuses the host-level actions; ordering keeps an app from starting before its database |
| Restart vs Apply | Restart does not apply saved changes; when the app shows "changes not applied", the buttons say so | People mix them up |
| Stopped apps | A stopped application stays stopped across a host reboot (`restart: unless-stopped`) and shows Stopped; Apply starts it again | Docker's own behaviour |

## Api

| Method | Route | Result |
|---|---|---|
| GET | `/docker-hosts/{hostId}/containers` | `DockerHostContainerListResponse { items: [{ id, name, image, imageId, state, status, createdAt, ports, project, service, managedBy }] }` |
| POST | `/docker-hosts/{hostId}/containers/actions` | body `{ action, containers }` → 204 |
| DELETE | `/docker-hosts/{hostId}/containers/{name}` | 204 |
| GET | `/docker-hosts/{hostId}/images` | `DockerImageListResponse { items: [{ id, tags, sizeBytes, createdAt, containers }] }` |
| DELETE | `/docker-hosts/{hostId}/images/{id}` | 204 |
| POST | `/docker-hosts/{hostId}/images/prune` | `DockerImagePruneResponse { deleted, reclaimedBytes }` |
| GET | `/docker-hosts/{hostId}/volumes?project=&sizes=` | as before; `project` optional (none = every volume of the host); each volume gains `managedBy` |
| POST | `/docker-apps/{id}/start` \| `stop` \| `restart` | `DockerAppResponse` (containers read again) |

`managedBy`: `{ kind: app | proxy | instance | project | none, appId, appName, project }`.

Errors: `DOCKER_CONTAINER_NOT_FOUND` (exists), `DOCKER_CONTAINER_PROTECTED`, `DOCKER_IMAGE_NOT_FOUND`,
`DOCKER_IMAGE_IN_USE`, `DOCKER_VOLUME_*` (exist), `DOCKER_APP_RUN_ACTIVE`, `DOCKER_APP_SYSTEM` (exist),
`DOCKER_HOST_UNREACHABLE` (502).

## Engine (`TimeOps.Docker`)

`DockerApiSession` gains: `ListContainersAsync` (all, with labels, ports and image id), `ContainerActionAsync(name,
action)` (`/start`, `/stop?t=10`, `/restart?t=10`; 304 = already so), `RemoveContainerAsync(name)` (`force=true`),
`ListImagesAsync`, `RemoveImageAsync(id)` (409 in use), `PruneImagesAsync` (`dangling=false`), and volumes host-wide.
Results (`NotFound`, `InUse`, `Done`) instead of exceptions for 404 / 409. Image ids are checked
(`sha256:` + 64 hex) and containers by `ContainerRef`; everything travels in the HTTP path, never a command line.

## UI

- Hosts list: a row opens the host's Containers page.
- Host sidebar: "All Docker hosts", then Containers, Images, Volumes.
- **Containers**: search and filters (managed by, state); table: name, managed by (badge, app link), image, state,
  ports, status, created; a row menu: Start / Stop / Restart / Delete (disabled with the reason for TimeOps itself or an
  active run; the delete dialog explains the consequence). Live toggle and Refresh.
- **Images**: search; table: tags, id, size, created, used by; Delete (disabled while used); **Remove unused images**
  (confirm, reports the space reclaimed).
- **Volumes**: the Volumes tab's table host-wide with a Managed by column; the same Backup… dialog and Delete.
- Application page: Start / Stop / Restart in the header (Start when stopped, else Stop and Restart; confirm for Stop and
  Restart; a note when changes are not applied); per-container Start / Stop / Restart in the Containers tab.

## Tests

Engine: an opt-in real-Docker test (list, stop, start, restart, remove a container; list images, remove one in use →
in use). Integration (`FakeDockerApi`): lists with managed by; actions in order and audited; TimeOps itself protected;
active run refused; delete container and image (in use refused); prune; host-wide volumes and the new volume rule;
application start / stop / restart in dependency order, system applications refused; unreachable host; another
workspace's host. SQLite and Postgres.

## Later

Logs and Exec from the host pages for any container; Networks; bulk selection; image pull; "Delete volumes too" on
uninstall; a host Overview (disk usage, Docker version).
