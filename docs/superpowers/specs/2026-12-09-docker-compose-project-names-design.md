# Docker compose project names (2026-12-09)

## Problem

The compose project of a Docker application was its name. Docker keeps named volumes after an uninstall (TimeOps never
removes them: they may hold data), so a new application with the name of a deleted one started on the old volumes. A
database image reads its password on the first start only (empty data directory): the new application generated a
new password and the old database refused it (seen with Teable: `password authentication failed for user "teable"`).

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Project name | Its own column `docker_applications.compose_project` (+ `docker_application_runs.compose_project`, the run's snapshot), set on create and never changed | The application name the person chose, its alias on the shared network, its domains and its compose file stay untouched; only names on the host carry the suffix |
| Format | `<name>-<suffix>`: the name (cut to 56 characters, trailing `-` removed) + `-` + 6 random `[a-z0-9]` (`DockerApp.NewComposeProject`) | Fits a DNS label (63); 36^6 ≈ 2·10^9 values, a clash is refused by the unique index on (`docker_host_id`, `compose_project`) and the create is not retried |
| Which applications | Every user application, template or pasted compose: the project travels as `docker compose -p`, never in the file | The same clash happens with a pasted file; nothing the person wrote changes |
| System applications | `timeops-proxy` and `timeops` keep their fixed project (= name) | `deploy/docker/install.sh` and `DockerProxy` rely on them |
| Existing rows | The migration copies `name` into `compose_project` (applications and runs) | Deployed applications keep their containers and volumes |
| Uses | Every host-side lookup reads the project: runs (directory `~/.timeops/docker/<project>`, `compose -p`), `compose ps` (refresh, route sync, proxy locator), start / stop / restart, the Volumes tab, `DockerOwnership.ByProject` | One place per concern; the name stays for display, the shared network alias and route file names |
| Delete with volumes | `DELETE …/docker/apps/{id}?deleteVolumes=true` removes the project's volumes (label `com.docker.compose.project`) through the Docker API before the application row, audited `docker.volume.delete` each; any failure (host unreachable, a volume in use) stops the delete and keeps the application | A failed half-delete must not lose the only record of which volumes were the application's |
| UI | The app page shows the project (muted, copy button); the delete dialog has "Also delete its volumes (data is lost)", unchecked by default | Find the containers and volumes on the server; nobody loses data by default |
| Containers of a failed apply | `DockerApp.OnHost` = deployed or containers seen at the last read (`HasContainers`); a failed `compose up` reads them (best effort). Uninstall is allowed when `OnHost`; delete without uninstall or forget answers `DOCKER_APP_DEPLOYED` | A failed first apply leaves running containers but never marks the application deployed: they could neither be uninstalled nor deleted cleanly |
| Delete with uninstall | `DELETE …?uninstall=true` (with `deleteVolumes` optional): when `OnHost`, the service queues an ordinary uninstall run (`IDockerAppRunService.StartAsync`: host lock, routes, log) and **the request waits** for it, reading its status from the database every second (not tracked), at most the app's timeout + 60 s; then volumes, then the row. Failed / cancelled / interrupted → `DOCKER_APP_UNINSTALL_FAILED`, still running at the deadline → `DOCKER_APP_UNINSTALL_STILL_RUNNING`, both 409 with `details.runId`; any exception becomes the first; nothing is deleted then | One call for the UI, the CLI and MCP; no new column (the run already exists); a dead process or a cut request leaves the app, and the same call again finishes the job (nothing on the host → no run) |
| Dialog | Opens with a Refresh (containers read again); when `OnHost`: "Uninstall first" (checked) → "Uninstall and delete", unchecked → "Forget" | The choice follows what runs on the host now |
| First-apply check for old volumes | Not built | With a random suffix a new application never meets old volumes |
| Orphaned volumes | Later (roadmap, next to volume backups): an "Orphaned" filter on the host's Volumes page (volumes of a project no application has) and a bulk clean-up | The host page can already delete any unused volume |

## Not affected

- Volumes declared with `name:` and services with `container_name:` in a pasted file keep their fixed names; the
  person chose them.
- `EnsureOwnedAsync` still refuses a project of the same name not started from TimeOps' file.
