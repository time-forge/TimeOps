# Instance domain: a domain for TimeOps itself (Docker)

Status: agreed 2026-12-07. Part of D5 ("TimeOps' own route") of `2026-12-05-docker-domains-design.md`, done the simple
way: TimeOps becomes a hidden system Docker app of the host it runs on, and its domain is an ordinary Docker domain.

## Problem

`deploy/docker/install.sh` runs TimeOps on `http://<ip>:8080`. Plain HTTP over the Internet sends passwords and the
session cookie in clear, and browsers refuse the Clipboard API there. The host's proxy (Traefik, `timeops-proxy`)
already gives Docker apps a domain with a Let's Encrypt certificate, but TimeOps is not one of those apps.

## Decisions

| Topic | Decision |
|---|---|
| Who adds the host | The user, as for any server: **Servers → Add server**, **Docker hosts → Add Docker host**, **Install proxy**. TimeOps never registers its own machine. |
| Where | **Settings → Instance domain**: a select of **proxies** (Docker hosts of the workspace whose proxy is installed) and the domain fields of the Add domain dialog (a name under a base domain, or a custom domain; HTTPS; HSTS). |
| How it is stored | A system Docker application named **`timeops`** (hardcoded, `DockerAppRole.Instance`) on that host, created on the first save. Its domains are ordinary `docker_application_domains` rows: DNS check, route sync, certificate status, base domains, HSTS are reused unchanged. |
| How the proxy reaches TimeOps | `install.sh` runs TimeOps as the **compose project `timeops`** (service `timeops`, container `timeops`), so compose gives it its own network `timeops_default`. The route sync finds the container with `compose -p timeops ps` like any app, joins that network and routes to `http://timeops:8080`. Nothing in the route sync changes. |
| No "is it Docker or Kubernetes" detection | The select lists proxies; a host is only accepted when the container `timeops` runs there (checked on save over SSH). Desktop has no such host: nothing to pick. |
| Kubernetes | Later: the same select gets clusters (ingress); the request already carries the target kind, a cluster target answers `INSTANCE_DOMAIN_CLUSTER_UNSUPPORTED` until cluster domains exist. |
| One domain | The instance app has **one** domain (Save replaces it). Redirects, paths and other services make no sense for TimeOps. |
| Access | `system admin` only (it changes how everyone reaches TimeOps). |
| Scope | Workspace-scoped like every Docker table (`/workspaces/{id}/instance-domain`); the Settings page uses the current workspace. |

## The `timeops` system application

- `DockerAppRole.Instance` (stored `instance`; the column is a string, no migration). Name `timeops`
  (`InstanceDomain.AppName`), service `timeops`, port `8080`.
- Created already **deployed** (`DockerApp.RecordExternal()`): TimeOps never applies, plans or uninstalls it;
  `install.sh` owns the container. Its stored compose file is a fixed stub naming the service (the domain checks read
  the services from it); it is never written to the host.
- Refused for the instance app (`DOCKER_APP_SYSTEM`, 409): update, delete, and every run (plan, apply, uninstall);
  on its Domains routes: a second domain, Generate, and any route other than service `timeops`, port 8080, path `/`,
  no redirect (`IDockerAppDomainService` enforces it for every caller). Refresh (health, containers) works as for any app.
- Saves: the use case saves more than once (the app, then the domain through `IDockerAppDomainService`, which saves
  itself with its outbox message), an accepted exception to "one `SaveChangesAsync` per use case" so the domain rules
  stay in one place. Order keeps it safe: on a move the new app and domain are saved first, and the old app is removed
  only after that; a refused domain deletes the app just created. During a move both apps exist for a moment;
  `FindInstanceAsync` returns the newest.
- Hidden from the Docker apps list. Its domain shows on the Domains page and in Settings.
- `timeops` is a reserved name: creating a user app named `timeops` answers `DOCKER_APP_NAME_RESERVED` (400).

## API

`/api/v1/workspaces/{workspaceId}/instance-domain`, policy `SystemAdmin`.

| Method | Body | Does |
|---|---|---|
| `GET` | | `InstanceDomainResponse`: the targets (proxies), the current target and domain (with DNS / route / certificate status) |
| `PUT` | `SetInstanceDomainRequest { targetKind: docker_host \| cluster, targetId, hostname, https?, hsts? }` | Checks the target (proxy installed, container `timeops` running there), creates the `timeops` app when missing (or moves it: the app on another host is deleted first), then creates or replaces its one domain through `IDockerAppDomainService` (service `timeops`, port 8080, path `/`). |
| `DELETE` | | Deletes the `timeops` app (its route is removed by the route sync). TimeOps stays reachable on `http://<ip>:8080`. |

Errors (`InstanceDomainErrors`): `INSTANCE_DOMAIN_CLUSTER_UNSUPPORTED` (400), `INSTANCE_DOMAIN_NO_PROXY` (409: the
host has no proxy), `INSTANCE_DOMAIN_NOT_HERE` (409: no running container `timeops` on that host),
`INSTANCE_DOMAIN_NOT_FOUND` (404: nothing to delete); plus the domain errors of `DomainErrors` (invalid, taken) and
`DOCKER_HOST_NOT_FOUND`, `DOCKER_HOST_UNREACHABLE`.

## install.sh

- Writes `/opt/timeops/compose.yaml` (project `timeops`, service and container `timeops`, external volume
  `timeops-data`, `env_file: /etc/timeops/master.env`, port `0.0.0.0:<port>:8080`, log rotation,
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`) and runs `docker compose -p timeops up -d`.
- An older install (plain `docker run` container `timeops`) is replaced on the next run; data and key stay.
- `uninstall.sh` uses `docker compose -p timeops down` (and removes the compose file on `--purge`).

## Out of scope

Closing port 8080 once a domain works (`--bind 127.0.0.1`), cluster targets, TimeOps registering its own machine,
moving the instance domain between workspaces.
