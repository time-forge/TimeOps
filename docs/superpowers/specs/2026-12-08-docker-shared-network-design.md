# Docker shared network (template databases reachable from other apps)

Status: phase 1 built (2026-12-08). Builds on `2026-12-04-docker-target-design.md`, `2026-12-04-docker-templates-design.md`
and `2026-12-05-docker-domains-design.md` (the proxy's `network connect`).

## Problem

Every Docker application is its own compose project with its own network (`<app>_default`). A PostgreSQL app installed
from a template is reachable only from its own containers: an app installed afterwards on the same host cannot connect
to it. "Install a database, then an app, and connect" must work without any configuration, while a user writing
their own compose file keeps full control.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Network | One network per Docker host, owned by TimeOps: **`timeops-network`** (`DockerNetworks.Shared`), bridge driver, label `io.timeops.owner=timeops` (`DockerNetworks.OwnerLabel`) | One fixed name: nothing to type wrong, TimeOps can always create it. Self-hosted PaaS tools studied on 2026-12-08 all use one fixed per-server network; none lets a user type its name for a database |
| Created | **Ensure = check, then create only when missing**: an existing network is used as it is, silently (no error, no warning, no "already exists" message). Done by **Check** on the Docker host and in step "Check Docker" of every plan **and** apply run (see "When it is checked") | A user's compose declaring it `external` never fails with "network not found", in plan (dry run) or apply |
| Plan creates it too | Yes (decided 2026-12-08, option A): creating an empty network TimeOps owns is preparing the host, like checking Docker and Compose; it touches no application and is idempotent | Without it, plan fails on a compose declaring the network (tested below) or has to swallow a compose error and report no changes. Plan stays exact: it sees what apply will do |
| Never removed | Uninstall, delete app and delete host leave it; TimeOps never deletes it | Other apps and the user's own compose projects may use it |
| Template databases | Always attached, **no checkbox, no free text**: after `up`, the container of the template's `connection.service` is attached with **`docker network connect` and the alias `<app name>`** | Zero configuration. The app name is unique per Docker host (it is the compose project name), readable (`postgres:5432`) |
| Alias only | The template's compose file is never changed to declare the network | Compose registers every service name (`db`, `mongo`, `redis`) as a hostname on each network it declares: two databases would both answer `db`, and an app's own `db` lookup could reach another app's database. `network connect` registers only the given alias (and the container name) |
| Which templates | Templates with a `connection` section (the databases), and since 2026-12-08 templates with a `web` section (tools such as pgAdmin, `2026-12-08-docker-app-templates-design.md`); system apps (proxy, instance) are not attached | The connection section already names the service other apps talk to |
| User compose | **Not attached by TimeOps, no setting in the UI.** A user who wants it declares `timeops-network` as `external` in their compose file; TimeOps guarantees it exists | The compose author knows what they do; TimeOps never rewrites a user's compose file (domains spec) |
| Isolation | Not offered in phase 1. Later, if asked: "Isolate from other apps" in Configuration → Advanced (off by default) | Every app on the host sees the database on the network, but still needs its password; a host belongs to one workspace |
| Constants | Every system name is a constant in the engine that owns it: `DockerNetworks.Shared`, `DockerNetworks.OwnerLabel` in `TimeOps.Docker`. The UI reads the name from the Api; docs quote it as a fixed value | AGENTS.md "No magic strings"; one place to rename |

## Engine (`TimeOps.Docker`)

- `DockerNetworks` (new, static): `Shared = "timeops-network"`, `OwnerLabel = "io.timeops.owner"`, `OwnerValue = "timeops"`.
- `DockerApiSession` (Docker API over `dial-stdio`, like the proxy's connect):
  - `EnsureNetworkAsync(string network, CancellationToken)` returns `NetworkEnsured { Created }`:
    1. `GET /networks/{name}`: found → return `Created = false`, **nothing else happens** (no create call, no error, no
       warning). A network of that name without TimeOps' label (made by hand) is used as it is too.
    2. 404 → `POST /networks/create` `{ Name, Driver: "bridge", Labels: { OwnerLabel: OwnerValue }, CheckDuplicate: true }`
       → `Created = true`.
    3. The create answers "already exists" (another run or `install.sh` created it between 1 and 2) → `Created = false`,
       not an error.
    Only other failures (daemon unreachable, permission) throw.
  - `ConnectNetworkAsync(network, container, aliases)`: gains `aliases` (`EndpointConfig.Aliases`). When the container is
    already attached without the alias (attached by hand), it is disconnected and connected again with it.
- `ContainerInfo` gains `Networks` (from `compose ps --format json`'s `Networks`, built-in networks dropped), stored with
  the containers of the run and the application. Containers recorded before have none (= unknown).

## Runs (`DockerAppRunExecutionService`)

- Plan and apply: "Check Docker" ensures the network. It logs a line only when it created it
  (`Created timeops-network`); an existing network logs nothing.
- Apply: a new step **"Join timeops-network"** (`DockerAppRunSteps.JoinNetwork`) after "Start services" for template apps with a connection: find the container of
  `connection.service` in `compose ps`, attach it with alias `<app name>`, log
  `postgres-db-1 joined timeops-network as postgres`. A failure fails the run (the containers are up, but other apps
  cannot reach the database: the user must see it). Scale > 1 is not supported by the database templates; with several
  containers of that service, each gets the alias (Docker answers with all of them).
- Uninstall: nothing to do (`compose down` removes the containers and with them their attachments).
- A container recreated outside a TimeOps apply (a hand-run `compose up`) loses the attachment: the next apply fixes it.
  Refresh and the health worker show it (`Networks` without `timeops-network`); repairing it automatically is phase 2.

## When it is checked

The check is one Docker API call and creates nothing when the network exists, so it runs every time the network is
needed rather than once:

| When | Why |
|---|---|
| Every plan and apply run, step "Check Docker" (before Validate and Plan changes) | The only moment compose needs it. It may have gone since: `docker network prune` removes every network no container uses, so `timeops-network` on a host without a database yet disappears on a routine clean-up; the next run brings it back without the user knowing |
| Check on a Docker host (also when the host is added) | A new host is ready at once for a compose declaring it |
| Not the health worker | Without a run nothing needs the network, and the worker only reads |

Tested on 2026-12-08 (Docker Compose v2) with a compose file declaring a missing network as `external`:
`compose config --services` passes, `compose --dry-run up -d` fails with
`network <name> declared as external, but could not be found` (and `up` the same). Without the ensure step a run of
such a compose fails in "Plan changes".

### `install.sh`

The installer of the platform image (`deploy/docker/install.sh`) creates the network beforehand on the machine that
runs TimeOps, with the same name and label, and the same rule: create only when missing.

```sh
docker network inspect timeops-network >/dev/null 2>&1 || \
  docker network create --driver bridge --label io.timeops.owner=timeops timeops-network
```

TimeOps still ensures it on every host: other Docker hosts never run `install.sh`. A shell script cannot reference the
C# constants, so a test reads `install.sh` and checks it uses `DockerNetworks.Shared` and `DockerNetworks.OwnerLabel` /
`OwnerValue`: renaming one without the other fails the build.

`install.sh` does not create it today: this change adds it. `uninstall.sh` leaves it (other apps may use it), like
TimeOps itself.

## Api

`DockerConnectionResponse` gains:

| Field | Value |
|---|---|
| `sharedNetwork` | `"timeops-network"` (`DockerNetworks.Shared`) when the main container is attached (its stored `Networks` holds it), else null |
| `sharedHost` | The alias, the app name, when attached; else null |

`internalHost` / `internalPort` stay (reachable from the app's own containers). The connection URL template is unchanged;
the client fills it with `sharedHost` when present.

## UI

- Connection card:
  - A row **"Other apps"**: `postgres:5432` + copy, with "on timeops-network". When the app is deployed but not attached
    (deployed before this change, or recreated by hand): "Not on timeops-network: apply to join it."
  - The URL is filled with `sharedHost` when present (pasted into another app's settings, it works), else the internal
    host as today.
  - **Copy compose snippet**: the lines a user's compose needs to reach the database:
    ```yaml
    services:
      <your-service>:
        networks: [default, timeops]
        environment:
          DATABASE_URL: "<the URL, password as in the card>"
    networks:
      timeops:
        external: true
        name: timeops-network
    ```
- No setting anywhere for the network (no checkbox, no free text).

## Docs

- `docs/api/docker.md`: connection fields, the network and when it is created.
- `docs/user-guide/docker-apps.md`: "Connect an app to a database": template apps by name; a compose file declares
  `timeops-network` as external; **name your services so they do not clash** (a service on `timeops-network` answers
  to its service name there too: prefer `n8n-web` to `web` or `db`, and reach databases by their app name).
- `.claude/rules/docker.md`: system names are constants (`DockerNetworks`); the shared network is never removed.

## Tests

- Engine (`TimeOps.Docker.Tests`, fake API): ensure on an existing network makes no create call and reports
  `Created = false`; on a missing one creates it once with the constant name and label (`Created = true`); a create
  answering "already exists" is `Created = false`, not an error; connect sends the alias; re-connect when attached
  without it; `ps` parses `Networks`.
- `install.sh` uses the same name and label as `DockerNetworks` (and only creates when `inspect` fails).
- Integration (SQLite and Postgres): apply of a template database logs the join step with `<app>` as alias; a failing
  connect fails the run; uninstall does not touch the network; the response has `sharedNetwork` / `sharedHost` only when
  the stored containers show the attachment; compose apps are never attached.
- `RealDockerTests` (opt-in): two template databases on one host are reachable as `<app1>` and `<app2>` from a third
  container on `timeops-network`, and `db` does not resolve there.

## Phases

1. **This change**: network (ensure in Check and every plan / apply), join step for template databases, connection
   fields, card row, snippet, `install.sh` creating it, docs, tests.
2. Repair a lost attachment (health worker), "Isolate from other apps", and the proxy joining `timeops-network` instead
   of each routed app's network (fewer connects; to decide in its own change).
