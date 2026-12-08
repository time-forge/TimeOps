# Docker resource limits (template applications)

Status: built (2026-12-08); advanced fields added the same day (see "Advanced"). Builds on `2026-12-04-docker-templates-design.md`.

## Problem

A template database runs without a limit: one busy or leaking container can take every core and all the memory of the
host and slow down or kill everything else on it (other apps, the proxy, TimeOps itself). The user needs a simple way to
cap a template application, when creating it and later.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Which apps | **Template applications only.** A compose application writes `deploy.resources.limits` in its own file (the user guide shows how) | TimeOps never rewrites a user's compose file (domains spec); a template's compose is TimeOps' own |
| Fields | **Memory limit and CPU limit** in view; **Advanced** (collapsed): memory reservation, swap, CPU shares, CPU set. All optional; empty = Docker's default (nothing written) | The two main ones protect the host; the advanced ones are for users who know them, explained in place. No CPU reservation (ignored by compose without Swarm) and **no swappiness**: on cgroup v2 hosts (Ubuntu 21.10+, Debian 11+, RHEL 9, i.e. nearly every current server) Docker discards it with a warning (`Memory swappiness discarded`, tested 2026-12-08), so a field would do nothing. It can come back shown only for hosts reporting cgroup v1 |
| Memory unit | Stored as **whole MiB** (`memory_limit_mib`, int). The UI types a number with a **MB / GB** select (GB × 1024 before saving) | One unit: no parsing of `512m` / `2G` / `1.5g`; compare and validate as numbers |
| CPU unit | Stored as **millicores** (`cpu_limit_millicores`, int: `500` = 0.5 core, `2000` = 2 cores). The UI types cores with up to two decimals (`0.5`, `1.25`, `2`) | No `decimal` column (SQLite stores it as text, `.claude/rules/database.md`); the Api keeps the entity's type (AGENTS.md: response contracts use the entity's CLR types) |
| When | On **create** (form section "Resource limits", collapsed, empty by default) and on **update** (Configuration tab). A change bumps `config_version` like any configuration change ("changes not applied"); the next apply recreates the container (its plan shows **recreate**) | Limits are part of the rendered compose file: same flow as a changed input |
| Where in the compose | The renderer adds `deploy.resources.limits.memory` (`<n>m`) and `deploy.resources.limits.cpus` (`"<cores>"`) to **every service** of the template | Docker Compose v2 applies both without Swarm. Templates have one service today; per-service limits come with the first multi-service template that needs them |
| One source | A template's own compose may not declare `deploy.resources` (the parser refuses it) | The limits come from the application only, never from two places |
| System apps | Not offered in the UI for the proxy (`role = proxy`) and the instance app (`role = instance`); their existing Api rules are unchanged | The proxy and TimeOps itself are not tuned from an app page in phase 1 |

## Advanced

| Field | Stored | Compose (service level unless noted) | Rules |
|---|---|---|---|
| Memory reservation | `memory_reservation_mib` int | `deploy.resources.reservations.memory: "<n>m"` | 6 to 1,048,576; not above the memory limit. A **soft** limit: applied only when the host runs short of memory, never a guaranteed amount (the UI says so) |
| Swap | `memory_swap_mib` int: the swap on top of the memory limit; `0` = no swap; `-1` = unlimited | `memswap_limit`: memory limit + swap (`"<n>m"`), or `-1` | needs a memory limit; `-1`, or 0 to 1,048,576. Docker's own field is memory **plus** swap; the UI asks for the swap alone and TimeOps adds them, so nobody confuses the two |
| CPU shares | `cpu_shares` int | `cpu_shares: <n>` | 2 to 262,144 (default 1024 when empty). A relative weight used only when the CPU is fully busy: 512 = half of a default container |
| CPU set | `cpuset` string(100) | `cpuset: "<list>"` | `0-3,5` form: numbers and ascending ranges, comma separated. The host's core count is not known yet: a core the host lacks fails the apply with Docker's message (`Requested CPUs are not available - requested 0-99, available: 0-1`) |

All tested on Docker 27 / Compose v2 on 2026-12-08 (`docker inspect`: `MemorySwap`, `MemoryReservation`, `CpuShares`,
`CpusetCpus`). The header still shows only memory and CPU.

## Validation (`CreateDockerAppRequestValidator`, `UpdateDockerAppRequestValidator`)

| Field | Rule | Message |
|---|---|---|
| `memoryLimitMib` | null, or 6 ≤ n ≤ 1,048,576 (1 TiB) | 6 MiB is the lowest limit Docker accepts |
| `cpuLimitMillicores` | null, or 10 ≤ n ≤ 256,000, a multiple of 10 | two decimals in cores; 256 cores as a sane upper bound |
| `memoryReservationMib` | null, or 6 ≤ n ≤ 1,048,576, and ≤ `memoryLimitMib` when both are set | soft limit, not a minimum |
| `memorySwapMib` | null, `-1`, or 0 ≤ n ≤ 1,048,576; only with `memoryLimitMib` | swap on top of the memory limit |
| `cpuShares` | null, or 2 ≤ n ≤ 262,144 | relative weight |
| `cpuset` | null, or ≤ 100 characters matching `0-3,5` (ranges ascending) | cores to run on |
| All | only with `template` (create) / on a template application (update) | 400 `DOCKER_APP_LIMITS_TEMPLATE_ONLY` |

The host's real size is not checked in phase 1 (TimeOps does not record a Docker host's CPU and memory yet): a limit
above the host's size simply never applies. Hints in the form (not errors): "Too little memory gets the container
killed when it runs out (out of memory). PostgreSQL, MySQL and MongoDB need at least 256 MB; Redis needs room for its
data." and "A low CPU limit only slows the container down."

## Model and Api

`docker_applications` gains nullable columns: `memory_limit_mib`, `cpu_limit_millicores`, and for "Advanced"
`memory_reservation_mib`, `memory_swap_mib`, `cpu_shares` (int) and `cpuset` (string(100)) (migration for SQLite
and Postgres, `docs/database.md`). `DockerApp`:

- constants `MinMemoryLimitMib = 6`, `MaxMemoryLimitMib = 1_048_576`, `MinCpuLimitMillicores = 10`,
  `MaxCpuLimitMillicores = 256_000`, `CpuLimitStepMillicores = 10` (used by the validators and the entity's guard);
- set by `SetLimits(memory, cpu, reservation, swap, shares, cpuset)` on the template create / update path (with
  `SetTemplate`); it refuses a value on a compose application, a reservation above the memory limit and swap without a
  memory limit.
- Applications created before this change have every limit null (nullable columns): they behave like an application
  without limits, and an update with limits marks them "changes not applied" like any other.

Contracts:

```csharp
public sealed record DockerResourceLimits(int? MemoryLimitMib, int? CpuLimitMillicores, int? MemoryReservationMib = null,
    int? MemorySwapMib = null, int? CpuShares = null, string? Cpuset = null);

CreateDockerAppRequest(..., DockerResourceLimits? Limits = null)   // null = no limits
UpdateDockerAppRequest(..., DockerResourceLimits? Limits = null)   // null = keep; { null, null } = remove both
DockerAppResponse(..., DockerResourceLimits Limits)                // { null, null } for compose apps and unlimited ones
```

Rendering: `DockerTemplateRenderer.Render(...)` gains the limits and writes them as parsed YAML nodes (no text
substitution, like inputs). Constants for the keys (`deploy`, `resources`, `limits`, `memory`, `cpus`) and the memory
suffix live in the renderer. The rendered compose file is stored and snapshotted on runs as today: runs and the engine
know nothing about limits.

Errors: `DOCKER_APP_LIMITS_TEMPLATE_ONLY` (400) in `DockerAppErrors`, documented in `docs/api/docker.md`.

## UI

- New app form (template source) and the Configuration tab of a template app: a section **Resource limits** under the
  template inputs.
  - **Memory limit**: number input + select `MB` / `GB`, placeholder "No limit".
  - **CPU limit**: number input with suffix "cores", step 0.01, placeholder "No limit".
  - The two hints above, a **Clear** button per field.
  - On the Configuration tab the values load from `limits`; saving sends `limits` (cleared fields as null).
- App page header details (template apps with a limit): `512 MB · 0.5 CPU` next to the template.
- Compose apps: no section; the user guide shows the compose lines instead.

## Docs

- `docs/api/docker.md`: the `limits` field on create / update / response, the rules, the new error code.
- `docs/user-guide/docker-apps.md`: "Resource limits" (template apps; what happens when a container reaches each limit;
  apply recreates it) and, for compose apps, the snippet:
  ```yaml
  services:
    web:
      deploy:
        resources:
          limits:
            memory: 512m
            cpus: "0.5"
  ```
  Also fix "Not yet": MySQL, Redis and MongoDB templates exist.
- `docs/ui.md`: the section in the new app form and the Configuration tab; the header details.
- `docs/database.md`: the two columns.

## Tests

- Renderer: limits written under every service as `deploy.resources.limits` (memory `<n>m`, cpus with up to two
  decimals, `1000` → `"1"`, `1250` → `"1.25"`); none when both are null; a template declaring `deploy.resources` is
  refused by the parser.
- Integration (SQLite and Postgres): create with limits → response and stored compose hold them; update changes them and
  marks changes not applied; `{ null, null }` removes them; `null` keeps them; bounds (5 / 6 MiB, 5 / 10 / 15
  millicores); limits on a compose app → 400 `DOCKER_APP_LIMITS_TEMPLATE_ONLY` (create and update); an application
  deployed without limits, updated with limits, shows "changes not applied" and the next apply writes them to the host.
- `RealDockerTests` (opt-in): a container started with the rendered limits shows them in `docker inspect`
  (`HostConfig.Memory`, `HostConfig.NanoCpus`).

## Phases

1. **This change**: memory and CPU limits for template applications, with the "Advanced" fields.
2. Later: show current usage next to the limits (on-demand `docker stats` through the Docker API, no agent); record a
   Docker host's CPU count and memory and check limits against them (and the CPU set against its cores); swappiness
   for cgroup v1 hosts if asked.
