# Environments for Docker applications (level 1): design

Status: agreed 2026-12-09. Extends `2026-11-13-environments-design.md` (Kubernetes applications) to Docker
applications. Secret group scopes by Docker host and environment are phase 2b of the Docker secrets
(`2026-12-04-docker-secrets-design.md`); promotion is level 2 of environments.

## Goal

A workspace that runs both Kubernetes and Docker applications has **one** list of stages (`dev`, `staging`, `prod`).
Docker applications pick one like Kubernetes applications do: a badge, a list filter, placement rules and the
protected confirmation. Nothing about how a Docker run deploys changes.

## Decisions

- **One `environments` table for every runtime.** No environment per runtime: the same `prod` labels a chart on a
  cluster and a compose project on a Docker host.
- **A Docker application picks at most one environment** (`docker_applications.environment_id`, nullable, single-column
  FK `ON DELETE SET NULL`, the same exception as `applications.environment_id`). It changes on update (a label, not
  part of a run's snapshot). System applications (`proxy`, `instance`) have none: a request naming one is refused
  (`DOCKER_APP_SYSTEM_ENVIRONMENT`), so TimeOps' own runs (proxy apply after a CA switch) never wait for a
  confirmation.
- **Rules get a target**: `cluster` (as before: cluster, null = any, + namespace pattern) or `docker_host` (Docker
  host, null = any Docker host; no namespace, stored `*`). Modes are unchanged (`default` pre-fills the form, `only`
  refuses other environments, or none, on save: `ENVIRONMENT_NOT_ALLOWED`). A rule of one target never matches a place
  of the other. Specificity for Docker host rules: a named host beats "any host"; ties by environment order.
- **Protected**: apply and uninstall runs of a Docker application in a protected environment need the name typed
  (`StartDockerAppRunRequest.ConfirmEnvironment`, ignoring case; `ENVIRONMENT_CONFIRMATION_REQUIRED`). Plan never does.
  Delete with uninstall passes the same value (`?confirmEnvironment=`) to the uninstall run it starts. Start / stop /
  restart are not runs and do not ask (later, with approvals).
- **Counts**: an environment's response counts its Kubernetes applications (`applicationCount`) and its Docker
  applications (`dockerApplicationCount`) apart; `violations` counts both runtimes.
- **Deleting an environment**: Docker applications lose the label (FK `SET NULL`), like Kubernetes applications.
  Deleting a Docker host removes the rules naming it (composite FK cascade), like a cluster.
- **Sidebar**: "Environments" leaves the Kubernetes section and sits under Overview, shown for every runtime mode.

## Data

| Table | Change |
|---|---|
| `environment_rules` | `target` (`cluster` \| `docker_host`, string 20, default `cluster` for existing rows); `docker_host_id` nullable, composite FK `(workspace_id, docker_host_id)` → `docker_hosts`, cascade. Index `(workspace_id, docker_host_id)` (FK) |
| `docker_applications` | `environment_id` nullable, single-column FK → `environments.id`, `ON DELETE SET NULL`. Index `(workspace_id, environment_id)` (list filter) |

## API

- `EnvironmentRuleRequest` gains `target` (default `cluster`) and `dockerHostId`. A `docker_host` rule has no
  `clusterId` and `namespacePattern` `*`; a `cluster` rule no `dockerHostId` (`VALIDATION_FAILED`). An unknown Docker
  host is `DOCKER_HOST_NOT_FOUND`. The response adds `target`, `dockerHostId`, `dockerHostName`.
- `GET …/environments/match/docker-host?dockerHostId=` → `EnvironmentMatchResponse` for the Docker form.
- Docker applications: `environmentId` on create and update (update: null = none, like Kubernetes applications);
  `environment` (`id`, `name`, `color`, `protected`) on the summary and the detail; `?environmentId=` filters the list.
- `StartDockerAppRunRequest.confirmEnvironment`; `DELETE …/docker-apps/{id}?uninstall=true&confirmEnvironment=`.

## UI

- Environments page: a rule row picks its target (Cluster or Docker host); the Docker host row has no namespace.
  Counts per runtime on each card.
- Docker application forms (compose and template): an Environment select pre-filled from the match for the chosen
  host; editing keeps the current one.
- Docker applications list: an Environment column (badge) and filter; the application page shows the badge.
- Apply and Uninstall of an application in a protected environment ask for the name (`ConfirmDialog`
  `confirmText`); Delete with uninstall too.
