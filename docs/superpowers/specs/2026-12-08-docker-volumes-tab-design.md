# Docker app Volumes tab

Status: built (2026-12-08). The delete rule below was relaxed the same day by `2026-12-08-docker-host-pages-design.md`: any volume no container uses may be deleted, except TimeOps' own. Builds on `2026-12-04-docker-target-design.md` (runs, projects) and
`2026-12-05-docker-container-exec-design.md` (Docker API over SSH).

## Problem

A Docker application keeps its data in Docker volumes (every template: `data:`, `db:`) or in host directories (bind
mounts in a user's compose file). TimeOps shows neither. Users learn a volume's name only from the compose file or
`docker volume ls` on the server. They cannot see how much space a volume takes. After an uninstall they have to
remove kept volumes by hand.

Volumes are named after the compose project (= the application name), so an application created again under the same
name silently reuses the old data and needs the old passwords and keys.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Name | Tab **Volumes** on the Docker app page (between Exec and Configuration) | Compose's own key: `volumes:` holds both named volumes and bind mounts. "Storage" is kept for backup destinations (S3) later |
| What it shows | **Named volumes** of the project and **bind mounts** of its containers | The two places an app's data lives |
| Source of truth | The Docker daemon, read on demand through the Docker API over SSH (`DockerApiSession`, `dial-stdio`); nothing stored in the database | Agentless; the host is the only one that knows. Same model as container logs |
| Service level | Host level: `IDockerVolumeService` (any volume of a host, filtered by compose project); the app page calls it with the app's project name, like Logs with container names (`.claude/rules/docker.md` "two levels of services") | A host page can list every volume later without a second read path |
| Volumes of a project | `GET /volumes` filtered by label `com.docker.compose.project=<project>`. This includes volumes kept after an uninstall (no container) | Exactly what compose created for the app, also when it is not running |
| Where it is mounted | One `GET /containers/json?all=true` filtered by the project label: every container of the project, **running or stopped**, with its `Mounts` (service from the compose service label) | One call, no compose file needed; a stopped container still holds its volumes, so it counts for "in use". (Changed from "`compose ps` + inspect each" while building) |
| Size | **On demand**: a "Show sizes" button calls `GET /system/df?type=volume` (API 1.42+; on 1.41 the full `/system/df`). Not on every tab open | Docker computes sizes by walking the files: slow on large volumes |
| Host path | Named volume: `Mountpoint` as a secondary line ("Docker's storage, root only"); bind mount: the **source path** as the main value | A named volume is used by name; a bind mount's host path *is* the data |
| Delete | **Superseded (2026-12-08, host pages spec): any volume no container uses, except TimeOps' own.** Originally: per volume, type-to-confirm with the volume name, **only when no container uses it** (Docker refuses with 409 anyway) and only for volumes of a **non-system** TimeOps application of this workspace (project label = an application's project, role not `proxy` / `instance`). Audited (`docker.volume.delete`, details: host, volume name) | A volume holds data that cannot be recovered; the host also holds TimeOps' own volume and the proxy's certificates |
| Trust anchor | The volume's `com.docker.compose.project` label decides which application it belongs to | Compose sets it; a volume labelled by hand with an application's name can only expose that workspace's own application |
| Bind mounts | Shown only; never deleted by TimeOps | A host directory may hold anything |
| Manual backup | "Copy backup command" per named volume: `docker run --rm -v <name>:/data:ro -v "$PWD":/backup alpine tar czf /backup/<name>-<date>.tgz -C /data .` (a constant template, the name inserted after validation) | Useful before scheduled backups exist; nothing runs from TimeOps |
| Reuse warning | Out of phase 1 (phase 2: the new app form warns when volumes of that project name already exist on the host) | Needs a host read while typing the name |

## Api

`GET /workspaces/{workspaceId}/docker-hosts/{dockerHostId}/volumes?project=<project>&sizes=<bool>`

```jsonc
{
  "project": "n8n",
  "volumes": [{
    "name": "n8n_db", "volume": "db",            // compose volume key (label com.docker.compose.volume)
    "driver": "local", "createdAt": "…Z", "mountpoint": "/var/lib/docker/volumes/n8n_db/_data",
    "sizeBytes": null,                           // set when sizes=true (null when Docker reports none)
    "mounts": [{ "service": "postgresql", "container": "n8n-postgresql-1", "destination": "/var/lib/postgresql/data", "readOnly": false }],
    "deletable": false                           // false while mounted, or not an application's volume
  }],
  "binds": [{ "service": "web", "container": "shop-web-1", "source": "/home/ubuntu/.timeops/docker/shop/html", "destination": "/usr/share/nginx/html", "readOnly": true }]
}
```

`DELETE /workspaces/{workspaceId}/docker-hosts/{dockerHostId}/volumes/{name}` → 204.

Errors (`DockerVolumeErrors`): `DOCKER_VOLUME_NOT_FOUND` (404), `DOCKER_VOLUME_IN_USE` (409, names the containers),
`DOCKER_VOLUME_NOT_DELETABLE` (409; since the host pages spec: TimeOps' own volume only), invalid name (400,
validation). Host unreachable: the existing Docker host errors.

## Engine (`TimeOps.Docker`)

- `VolumeRef`: a validated volume name (`^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,254}$`), like `ContainerRef`; URL-encoded in the
  path, never in a command line.
- `DockerApiSession` (`DockerClient.Volumes.cs`): `ListVolumesAsync(project)`, `InspectVolumeAsync(name)`,
  `ListProjectMountsAsync(project)`, `ListVolumeUsersAsync(name)` (the containers named in "in use"), `VolumeSizesAsync()`,
  `RemoveVolumeAsync(name)` (409 → in use, 404 → not found). Label and filter names are constants
  (`DockerLabels.ComposeProject`, `ComposeVolume`).
- No new script: everything goes through the Docker API.

## UI

- Tab **Volumes** (`?tab=volumes`): a table of named volumes: name (copy), mounted at (service · path, or "Not mounted"
  for a kept volume), size (after "Show sizes"), created. Row actions: Copy backup command, Delete (destructive,
  type-to-confirm with the name; disabled with a tooltip while mounted, or when not deletable).
- Below, **Bind mounts** (when any): service, host path (copy), container path, read-only badge.
- Empty state before the first apply: "Volumes appear after the first apply."
- Uninstalled app: its kept volumes are listed, with Delete enabled. The uninstall confirmation says
  "Volumes are kept: delete them in the Volumes tab".
- Refresh button; no polling (a host read per open, like Logs).

## Docs

`docs/api/docker.md` (endpoints, errors), `docs/ui.md` (tab), `docs/user-guide/docker-apps.md` ("Volumes": names,
reuse under the same app name, manual backup, delete), `.claude/rules/docker.md` (volume service, deletion guard),
`docs/roadmap.md`.

## Tests

- Engine: `DockerApiSession` against a scripted stream: list with the project filter, mounts from inspect, sizes,
  remove (204 / 404 / 409).
- Integration (`FakeDockerApi`): list for a running app (volumes + mounts) and an uninstalled one (kept, deletable);
  delete succeeds and is audited; mounted → `DOCKER_VOLUME_IN_USE`; the proxy's project, or a volume of no application
  → `DOCKER_VOLUME_NOT_DELETABLE`; host unreachable (old Docker API) → 502; another workspace's host → not found; bad
  name → 400.
- `RealDockerTests` (opt-in): a template app's volumes listed with a size, deleted after uninstall.

## Phases

1. **This spec**: the Volumes tab (list, mounts, sizes on demand, delete with the guard, copy backup command).
2. An uninstall option "Delete volumes too"; the reuse warning in the new app form; a host-level Volumes page (every
   volume of a host, orphans included).
3. Scheduled backups of volumes (and dumps for database templates) to S3-compatible storage, restore.
