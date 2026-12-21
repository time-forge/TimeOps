# TimeOps – Roadmap (C# / .NET 10)

> **TimeOps** – Self-hosted Build, Deploy & Provisioning Platform

Goal: a **self-hosted** product (each user installs it themselves) that can:

1. Provision servers over SSH (agentless configuration management): install k3s (later k8s), firewall, SSH hardening (section 5)
2. Authenticate with GitHub and fetch source code (section 1)
3. Build Docker images from a **Dockerfile** using **BuildKit** (section 2)
4. Push images to a registry (section 3)
5. Deploy to **Docker** or **k3s/k8s** (section 4)

It ships as two hosts over the same backend layers:

- **`timeops` CLI**: installed by the user, runs locally, SQLite only. Provisions servers and clusters.
- **TimeOps platform**: ASP.NET Core API + React UI. Everything above, including provisioning remote machines.

### Phases

| Phase | Scope | Sections |
|---|---|---|
| **1. Engine + Api + React** (first) | `TimeOps.Provisioning` engine, Api (provisioning endpoints, runs as jobs, SignalR, OpenAPI), React UI for servers/clusters/run logs; k3s single-node cluster | 0.3, 5 |
| ~~2. Desktop app~~ | Dropped 2026-12-19: TimeOps is a PaaS that runs on a server (container image, Kubernetes); code in git history (last in commit `932f8b6`) | — |
| 3. Platform features | GitHub, build, push, deploy; server mode with login; SQLite or Postgres | 1–4 |
| Later | `timeops` CLI; k3s agents (multi-node), k3s HA, k8s (kubeadm) | 5.4, 5.7 |

Database: SQLite first for every host (CLI, Api); the Api switches to Postgres by configuration.

### Modules (the menu) and status

The global menu (`docs/ui.md` "Navigation", `frontend/src/config/navigation.ts`) lists every module; planned ones are
shown as **Soon**. The **workspace is the project**: no project level above it. Status as of 2026-11-13. Since
2026-12-07 the menu groups the runtimes into a **Docker** section (hosts, apps, templates since 2026-12-08) and a **Kubernetes** section (clusters,
applications, charts, catalog); since 2026-12-09 **Environments** sit under Overview, shared by both runtimes. The
table below keeps its module groups.

| Group | Module | Status | Plan |
|---|---|---|---|
| Infrastructure | Servers, Clusters | built | §5, `docs/kubernetes.md` |
| Applications | Applications | built (Helm repo, OCI, plain YAML, Git; plan / apply / uninstall; live tree) | `docs/application-delivery.md` |
| | Environments | built (level 1: labels, order, protection, placement rules, scopes by environment; Docker apps too since 2026-12-09: Docker host rules, protected apply / uninstall) | `docs/api/environments.md`, spec `2026-12-09-docker-app-environments-design.md`; promotion is level 2; secret scopes by environment for Docker apps with phase 2b |
| | Charts | built (public Helm repositories by URL: list, versions, README, values; create application) | `docs/api/charts.md`; private repositories, OCI, Artifact Hub later |
| | Catalog | soon | Ready-made applications (n8n, PostgreSQL…) installed in one click from templates, on top of Charts |
| | Docker templates | built (2026-12-08): Docker → Templates, the built-in templates as cards, Deploy opens the new app form on one; a template's `version` takes any image tag (suggestions or typed, `latest` with a warning) | `docs/api/docker.md`; more templates (n8n…) by adding files; the Kubernetes Catalog stays separate |
| | Docker resource limits | built (2026-12-08): memory and CPU limits for template apps (create form, Configuration tab), written as `deploy.resources.limits` | spec `2026-12-08-docker-resource-limits-design.md`; phase 2: current usage next to the limits (on-demand `docker stats`), check against the host's size |
| | Docker app templates: pgAdmin, CloudBeaver, Redis Insight, Uptime Kuma, n8n, NocoDB, Umami, WordPress, Teable, NocoBase, Grist, Appsmith, Databasus, ntfy, Prometheus, Grafana, Node exporter, Loki, Alloy, Gitea, Keycloak, phpMyAdmin, Ghost, Directus, Healthchecks, Metabase, Vaultwarden, Docker Registry, Cloudflare Tunnel | built (2026-12-08; Appsmith, Databasus, ntfy 2026-12-09; Prometheus, Grafana 2026-12-10; Node exporter, Loki, Alloy, Gitea, Keycloak, phpMyAdmin, Ghost, Directus, Healthchecks, Metabase, Vaultwarden, Docker Registry 2026-12-11; Cloudflare Tunnel 2026-12-18, remotely managed, with the first required secret input: the token is typed or referenced, never generated): a template `web` section (domain default port, joins the shared network); n8n, NocoDB and Umami with their own PostgreSQL, WordPress with its own MariaDB, Teable with its own PostgreSQL and Redis, NocoBase with its own PostgreSQL, Grist, Appsmith, Databasus, ntfy, Prometheus, Grafana, Node exporter, Loki and Alloy alone (the metrics and logs stack: `docs/user-guide/monitoring.md`) | spec `2026-12-08-docker-app-templates-design.md`; later: pick an existing PostgreSQL application for apps that need one |
| | Docker database templates: MariaDB, Dragonfly, ClickHouse, Qdrant, Chroma, Valkey, Elasticsearch, SQL Server, RabbitMQ, Meilisearch | built (2026-12-08; RabbitMQ, Meilisearch 2026-12-09) | spec `2026-12-08-docker-database-templates-design.md` |
| | Docker host pages; app start / stop / restart | built (2026-12-08): a host's own menu with Containers (start / stop / restart / delete), Images (delete, remove unused) and Volumes (host-wide), who manages each; TimeOps itself protected; app Start / Stop / Restart in dependency order; container page (Overview from inspect without env / command, Logs, Exec) and a Networks page built (2026-12-10); unused networks (delete, remove unused) and address pool use built (2026-12-10); host Overview (disk, usage by kind, daemon facts, build cache prune) built (2026-12-10) | spec `2026-12-08-docker-host-pages-design.md`, `2026-12-10-docker-container-detail-and-networks-design.md`, `2026-12-10-docker-network-cleanup-design.md`, `2026-12-10-docker-host-overview-design.md`; next: container events; later: scheduled cleanup (kept by default), stats, bulk selection, image pull |
| | Docker app Volumes tab | built (2026-12-08): named volumes (kept ones too) and bind mounts of an app, read from the daemon (Docker API), sizes on demand, guarded delete (audited), copy a backup command | spec `2026-12-08-docker-volumes-tab-design.md`; phase 2 built: a host-level Volumes page (2026-12-08), "also delete its volumes" on app delete and no reuse of a deleted app's volumes (compose project names, 2026-12-09); phase 3: scheduled backups to S3-compatible storage |
| | Docker compose project names | built (2026-12-09): each new app's compose project is its name plus a random suffix (`compose_project`), so it never starts on a deleted app's volumes; delete can remove the app's volumes too | spec `2026-12-09-docker-compose-project-names-design.md`; later: an "Orphaned" filter on the host's Volumes page (volumes of a project no app has) with a bulk clean-up |
| | Docker volume backups | backlog | Features: scheduled backups per volume (frequency or cron, timezone, timeout); "Backup now"; destinations on the server (local) and/or S3-compatible storage; retention per destination (keep N backups, N days, or at most N GB); option to stop the app's containers during a backup for consistent files, started again after (with recovery when the start fails); backup history per volume (status, size, duration), download a backup, delete a backup; restore a backup into the volume; an alert when no backup ran for N days. Databases from templates: a dump (`pg_dump`, `mysqldump`, `mongodump`, …) instead of copying the volume, consistent without stopping. Agentless: runs over SSH and the Docker API, scheduled as a leased job in the database; settings stored per application and volume name (the volume list itself stays read from Docker) |
| | Docker app config files ("Files") | backlog (decided 2026-12-08: not needed yet; directories and config files work through the compose file, see the user guide "Data, directories and config files in a compose file") | Today: Compose's own `configs:` with inline `content:` (Compose 2.23+, tested 2026-12-08) puts a config file in a container from the compose file, `${...}` interpolated, so `${{ secrets.NAME }}` works inside it; a template can declare one the same way (`{{ inputs.x }}` inside the string). Limit: the compose file is at most 64,000 bytes (`DockerApp.ComposeMaxBytes`), so only small text files; large or binary files (assets, models, GeoIP data) go in a volume or a bind mount, or in the image. If needed later: a table of files per application (encrypted content, path under `~/.timeops/docker/<app>/`, mode), written with the compose file on each apply (base64 in the script, path checked to stay in the project directory, snapshot on the run), a template `files:` section, a file editor on the Configuration tab, and "load from server" to see a file changed by hand |
| | Docker shared network | built (2026-12-08, phase 1): `timeops-network` on every Docker host (ensured by Check and every plan / apply, created by install.sh, never removed); template databases join it under the app's name; connection card "Other apps" + compose snippet | spec `2026-12-08-docker-shared-network-design.md`; phase 2: repair a lost attachment (health worker), "Isolate from other apps", the proxy on `timeops-network` |
| Source & build | Repositories | built (Git over HTTPS, credentials) | `docs/application-delivery.md` item 5 |
| | **Builds** (CI) | built (2026-12-12): one-off builds from a repository or an allowed directory on a Docker host, live log, cancel, rebuild | spec `2026-12-12-builds-engine-design.md`, `2026-12-12-builds-design.md`; next: push to a registry, build args / secrets in the form, on push (webhooks), Railpack, Kubernetes (`buildctl`) |
| | **Pipelines** | built (2026-12-20): a saved YAML (`kind: Pipeline`) with sources, `build` and `deploy` steps, one tag per run, started by hand, live progress, cancel, "Deploy this version" | Docker applications only (clusters need a registry, later); images reach applications through `${{ vars.NAME }}`; spec `2026-12-20-pipelines-design.md` |
| | **Triggers** | planned, after Pipelines (decided 2026-12-20) | A feature of its own that calls a pipeline, never part of the pipeline file or of an application: `push` by polling Git first (works behind NAT), webhooks later as "check now", then schedules; table and rules in spec `2026-12-20-pipelines-design.md` "Later" |
| | **Registries** | soon | §3; a `registry` credential kind in the library |
| Networking | Domains, Certificates | D1 done (Docker), certificate status + CA switch done (Docker, C1/C1b), D2 base domains done (Docker, 2026-12-07), instance domain done (Docker, part of D5, 2026-12-07), D3–D5 next | Docker first (Traefik per Docker host, file provider, ACME HTTP-01), clusters later: see "Domains and certificates (decided 2026-12-05)" below |
| ~~Data protection~~ | ~~Backups, Schedules~~ | **dropped** (2026-11-15) | Not built into TimeOps: see "Backups (decided 2026-11-15)" below |
| Observe | Runs | built | [conventions](developer-guide/conventions.md#runs-and-background-work) |
| | Audit log | built (range, category, cluster, search; cursor paging) | `docs/api/audit.md`; actor and object-history filters later |
| | Monitoring | built (step 1: live overview, `docs/api/monitoring.md`) | See "Monitoring plan" below |
| | Alerts | soon | Thresholds on the monitoring numbers; notifications |
| Security | Secrets, Variables, Credentials | built (Variables: 2026-12-20) | `docs/api/secrets.md`, `docs/api/variables.md`, `docs/api/credentials.md` |
| | Security hardening | in progress (2026-12-12): items `SEC-xx` with status; phase 1 started, SEC-01 (hub origin check), SEC-02 (`__Host-` session cookie), SEC-10 (trusted proxies), SEC-11 (closing port 8080, documented) and SEC-21 (sign-in rate limit) done; security rules (SEC-40, SEC-45): rate limits and custom rules (allow / block by client IP, SEC-42) done (Settings → Security) | `docs/security.md` |
| Navigation | Runtime mode (Settings → Navigation) | built (2026-12-07): menu sections Docker / Kubernetes; a workspace shows all, Docker only or Kubernetes only | `docs/api/settings.md`; stored as section `navigation` of the `settings` table (2026-12-08), where the appsettings areas move next; Overview follows it (`GET /overview`, `docs/api/overview.md`, 2026-12-08; UI next); later: a Docker host page with its own menu |
| Administration | Users | in progress (2026-12-15) | List, create, change roles, add roles: built (`docs/api/users.md`); roles are enforced (`docs/api/permissions.md`); system admins choose what `user` may do (Administration → Roles); the UI does not hide by role, it shows the Api's refusal; lock, unlock and delete: built 2026-12-16 (later: OIDC SSO) |
| | Integrations | soon | Git / DNS providers, notification channels (Slack, email, webhook) |
| | Settings | built | |
| Integrations | MCP server | built: personal access tokens (Settings → Access tokens); read-only tools for applications and clusters (resources, events, pod logs) | `docs/mcp.md`; next: run logs, servers; writes behind `mcp:write` |

#### Monitoring plan (decided 2026-11-13)

- **Step 1 (option A, no new storage)**, built 2026-11-13: `GET /api/v1/workspaces/{ws}/monitoring/overview` behind
  `IMonitoringService` (Application) / `MonitoringService` (Infra). It assembles what exists: server samples
  (`server_metric_samples`, the SSH monitoring worker), nodes / pods / `metrics.k8s.io` usage through the Kubernetes
  API (k3s ships metrics-server), application health (the resource tree logic). One page: servers, clusters,
  applications, and an "needs attention" list (unreachable servers, full disks, failing pods, degraded applications).
- **Step 2 (2026-12-05)**: background health checks of applications, the current health stored per application in
  `app_health` (one shared table for every kind, no history yet), read by `GET …/app-health` and the applications list.
  Cluster applications and Docker applications (phase 2: their worker calls Refresh; runs record it too). Spec `docs/superpowers/specs/2026-12-05-app-health-monitoring-design.md`.
- **Later (option B)**: a port `IMetricsSource` in `TimeOps.Application/Abstractions/` with today's sources as the
  first adapter and Prometheus / VictoriaMetrics (installable from the Catalog) as a second, chosen by configuration
  like `Platform:Mode`. The contract only gains fields (time ranges, long history); the UI keeps working.
- **Alerts** read the same service (thresholds on its numbers, degraded applications) and send through notifications.
- Not chosen: TimeOps storing cluster / pod metrics itself (option C): the tables would grow fast and redo what
  Prometheus does better.

#### Backups (decided 2026-11-15)

- **TimeOps does not back up application data itself.** Volume and database backups are a deep field (consistency,
  storage-specific snapshots, multi-node, verification) that dedicated tools already do well, and TimeOps' strength is
  provisioning and deployment. Like GitOps tools, TimeOps keeps the **configuration** (its own database: applications,
  secrets, key ring; back it up as a file) and leaves **data** to:
  - **Velero** (file-system backup with kopia, or volume snapshots) for PVCs;
  - the database operator's own backups (**CloudNativePG** `Backup` / `ScheduledBackup` to S3);
  - the storage layer (Longhorn backups, cloud volume snapshots).
- CNPG backups: walkthrough `docs/user-guide/walkthroughs/postgres-cnpg-backup.md` (Barman Cloud Plugin to S3 storage;
  backup, test restore and point-in-time restore in place verified on k3s 2026-11-30).
- MongoDB (Percona) backups: walkthrough `docs/user-guide/walkthroughs/mongodb-psmdb-backup.md` (PBM to S3 storage;
  backup, oplog and a test restore verified on k3s 2026-11-30, in-place / point-in-time restore not yet).
- Later: a Velero walkthrough, and Velero in the **Catalog** (one-click install).
- A first in-house version (restic Jobs, S3 destinations, schedules, restore points; spec
  `docs/superpowers/specs/2026-11-15-backups-design.md`) is kept on the unmerged branch `feat/backups-part1` for reference.

#### Domains and certificates (decided 2026-12-05)

Spec: `docs/superpowers/specs/2026-12-05-docker-domains-design.md` (Docker first, phases D1–D5; clusters later).
How it works now (diagrams, Docker done, Kubernetes plan): `docs/proxy.md`.
Studied: self-hosted PaaS tools, hosted PaaS platforms, deploy tools, on-demand TLS in other proxies; what was
taken and changed is listed in the spec's "Prior art".

- **One Traefik container per Docker host, file provider only: no `docker.sock` mount, no labels** (label-based
  setups need both; a socket in an Internet-facing container is root on the host). The proxy is a **system Docker app** from a built-in
  template `timeops-proxy` (`docker_applications.role = proxy`): install, update, logs, exec, health as any app.
- **The proxy joins each routed app's networks** (`docker network connect`); upstream = the container name. The
  user's compose file is never rewritten and app containers never restart for a domain (a shared network injected
  into every compose file was rejected). One route file per app in the proxy's `dynamic/` directory.
- **A domain lives apart from the app and takes effect at once**: saving marks it `pending` and a route sync worker
  (per host, its own lease) joins networks, rewrites the route file and probes. Domains are not app runs: no host run
  lock, never block or fail a plan / apply / uninstall, never mark "needs apply"; their state (route, DNS, certificate)
  shows only in the app's Domains tab. App apply / proxy apply only mark domains `pending`; uninstall cleans up first.
- **Certificates**: Let's Encrypt HTTP-01 now (ACME email, staging switch), only for known hostnames (the catch-all
  route has no resolver). Status read by a TLS probe on the host, never from `acme.json` (no private key leaves the
  host). Wildcards later through DNS-01 with **Traefik holding a zone-scoped DNS token** (renewals work while TimeOps
  is off); **option B kept**: TimeOps runs ACME itself and uploads certificates, the token never leaves TimeOps
  (switch = one `ICertificateIssuer` implementation).
- **DNS check per domain** (public resolvers, A and AAAA, Cloudflare-proxied counts as OK, warns and never blocks),
  "DNS entries" dialog with the records to create and Recheck; DNS status and certificate status shown apart.
  Generated `sslip.io` domains are HTTP only and skip the check.
- **Tables per runtime, shared code**: `docker_application_domains` (child of `DockerApp`,
  `unique (docker_host_id, hostname, path)`) now; `docker_host_routes` (D5) and `application_domains` (clusters,
  `unique (cluster_id, hostname)`) later. A single polymorphic `domains` table was rejected (a row would belong to two
  aggregates; uniqueness scopes differ). The same hostname elsewhere in the workspace is a warning.
- **Services split by responsibility** (spec "Services"): runtime-neutral ones in `Features/DomainNames` (`Hostname`,
  `IDomainDnsChecker`, `IDnsRecordSuggester`, `IGeneratedDomainFactory`, `ICertificateIssuer`, `IDomainCheckService`;
  `IDnsResolver` / `IDnsProvider` ports), Docker ones in `Features/Docker` (`IProxyRouteRenderer`, `IDockerRouteSync`,
  `ICertificateProbe`, `IPublicAddressDetector`, `IDockerAppDomainService`, `IDockerProxyService`). Clusters and a
  second proxy, DNS provider or certificate issuer are new implementations, not changes.
- **Order**: D1 proxy + domains + DNS check + HTTP-01 + probe + sslip.io; D2 base domains (done 2026-12-07:
  `base_domains`, several per Docker host with a default, `*.apps.example.com` created once by the user; spec
  `2026-12-07-base-domains-design.md`); D3 `dns_provider` credential (Cloudflare) and records created
  automatically (`managed_dns_records`, delete only what TimeOps owns); D4 wildcard certificates (DNS-01); D5 host
  routes (a process on the host; TimeOps itself is done 2026-12-07 as the system Docker app `timeops`, spec
  `2026-12-07-instance-domain-design.md`) and uploaded certificates; then cluster domains (cert-manager or the
  k3s Traefik, the same `dns_provider` credential for DNS-01).
- **Self-hosting on one VPS** (direction, to confirm in its own spec): an `install.sh` installs Docker + compose
  (`live-restore` on), then runs TimeOps (Api + UI, SQLite) and the proxy as compose projects; TimeOps publishes no
  public port (only `127.0.0.1:<port>`, SSH-tunnel fallback): the proxy first routes `http://<ip>` to it, then
  `Host(<domain>)` with TLS once a domain is set, by rewriting a file (no container recreate). The machine is
  registered as "This server" and managed over SSH to itself like any server (key added to `authorized_keys` by the
  installer); TimeOps refuses to remove or reinstall Docker on it. Updates: a run backs up SQLite, SSHes to "This
  server", `docker compose pull`, then `setsid nohup … docker compose up -d --wait` (survives the old container
  stopping) and a status file the new container reads; roll back to the previous tag on failure. A binary + systemd
  install stays a later option.

Cross-cutting, not a menu entry: **notifications** (used by runs, builds, alerts), **API tokens** (CLI and CI),
**server maintenance** (OS updates, k3s upgrades, SSH key rotation; provisioning profiles).

---

## 0. Architecture overview

```
                 ┌──────────────────────────────────────────────┐
                 │ TimeOps.Provisioning (engine, no DB)          │
                 │ YAML profiles · facts · check → apply → verify│
                 └──────────────────────┬───────────────────────┘
                                        │
                 ┌──────────────────────┴───────────────────────┐
                 │ Domains · Contracts · Application · Infra     │
                 │ services, EF Core (SQLite / Postgres), adapters│
                 └───────────┬───────────────────────┬──────────┘
                             ▼                       ▼
                ┌──────────────────────┐   ┌──────────────────────────────┐
                │ TimeOps.Cli           │   │ TimeOps.Api                   │◀── React UI (frontend/)
                │ SQLite only           │   │ SQLite or Postgres            │◀── GitHub webhook
                │ logs → terminal       │   │ logs → SignalR, jobs → worker │
                └──────────────────────┘   └──────────────────────────────┘
```

The platform's build and deploy side is designed around ports so it can run on both Docker and Kubernetes:

```csharp
public interface IGitSourceProvider { Task<string> CloneAsync(GitSource src, string workDir, CancellationToken ct); }
public interface IImageBuilder      { Task<string> BuildAsync(BuildRequest req, CancellationToken ct); }
public interface IDeploymentTarget  { Task DeployAsync(AppSpec app, string imageTag, CancellationToken ct); /* restart, rollback, logs, status */ }
```

The Api selects the implementation via the `Platform:Mode = docker | kubernetes` setting.

### 0.1 Repository layout

Projects, layers and conventions for contributors: [developer guide](developer-guide/README.md).

```
TimeOps/
├── AGENTS.md · CLAUDE.md · README.md
├── .claude/                     rules/, agents/
├── .github/workflows/           release.yml (tag → tests, image, release; docs/releases.md) · backend.yml · frontend.yml (PR checks, later)
├── docs/                        roadmap.md (this file)
├── backend/
│   ├── TimeOps.slnx · global.json · Directory.Build.props · Directory.Packages.props
│   ├── Core/   TimeOps.EfCore.Extensions, TimeOps.Security, TimeOps.Security.AspNetCore
│   ├── Src/    TimeOps.Provisioning · TimeOps.Domains · TimeOps.Contracts · TimeOps.Application
│   │           TimeOps.Infra · TimeOps.Migrations.Sqlite · TimeOps.Migrations.Postgres
│   │           TimeOps.Cli · TimeOps.Api
│   └── Tests/  TimeOps.IntegrationTests · TimeOps.Provisioning.E2E
├── frontend/                    React (Vite + TypeScript), phase 3
└── deploy/                      docker/Dockerfile · docker/install.sh · docker/uninstall.sh · k8s/
```

| Project | Type | Responsibility | Main packages (planned) |
|---|---|---|---|
| **TimeOps.EfCore.Extensions** | Class library | Generic `IRepository<T>`, `Entity`/`AuditedEntity` (UTC `DateTime`), EF helpers | EF Core |
| **TimeOps.Security** | Class library | Security rules: matching, validation, snapshot; reusable, no database, no ASP.NET | — |
| **TimeOps.Security.AspNetCore** | Class library | Middleware for the security rules: rate limit counting, refresh; reusable, no database | ASP.NET framework |
| **TimeOps.Provisioning** | Class library | Configuration-management engine: YAML profiles/playbooks, facts, step engine, SSH transport, built-in profiles. **No EF, ASP.NET, Wolverine or other TimeOps projects** | SSH.NET, YamlDotNet |
| **TimeOps.Domains** | Class library | Entities and repository interfaces (`Server`, `Cluster`, `ClusterNode`, `ProvisionRun`; later `App`, `BuildJob`, `Deployment`) | – |
| **TimeOps.Contracts** | Class library | Request/response records, command/query messages | – |
| **TimeOps.Application** | Class library | Service interfaces per feature (one method per use case), validators, error catalogs, mappings; ports (`IGitSourceProvider`, `IImageBuilder`, `IDeploymentTarget`, `IProxyProvider`, `IBuildQueue`). **No ASP.NET** | FluentResults, FluentValidation |
| **TimeOps.Infra** | Class library | Service implementations (`Services/{Feature}`, through Domain repositories only), repositories, `AppDbContext`, EF configurations, `AddTimeOpsData(...)`, adapters `Git/` (GitHub App tokens, webhooks; cloning is `TimeOps.Sources`), `Build/`, `Deploy/`, `Proxy/`, host key store. **No ASP.NET** | EF Core, Scrutor, Octokit, CliWrap, KubernetesClient |
| **TimeOps.Migrations.Sqlite / .Postgres** | Class library | EF migrations, one project per provider | EF Core provider |
| **TimeOps.Cli** | Console | `timeops` binary: commands → services, terminal reporter, SQLite at `~/.timeops/timeops.db` | System.CommandLine, Spectre.Console |
| **TimeOps.Api** | ASP.NET Core | Minimal API endpoints, SignalR, job worker, provider switch, serves the React build | SignalR, DataProtection |

**Project dependencies** (downward only):

```
Provisioning ◀── Application
Core/EfCore.Extensions ◀── Domains
Domains, Contracts ◀── Application ◀── Infra ◀── Migrations.* ◀── Cli, Api
Contracts ◀── Cli, Api
```

The CLI references only `Migrations.Sqlite`; the Api references both migration projects.

DI registration by mode (Api):

```csharp
var mode = builder.Configuration["Platform:Mode"]; // docker | kubernetes

builder.Services.AddTimeOpsGit();
builder.Services.AddTimeOpsProxy(builder.Configuration);

if (mode == "kubernetes")
{
    builder.Services.AddSingleton<IImageBuilder, BuildKitImageBuilder>();
    builder.Services.AddSingleton<IDeploymentTarget, KubernetesTarget>();
}
else
{
    builder.Services.AddSingleton<IImageBuilder, DockerBuildxImageBuilder>();
    builder.Services.AddSingleton<IDeploymentTarget, DockerTarget>();
}
```

Each adapter group in `TimeOps.Infra` exposes an `AddTimeOpsXxx()` extension method so the hosts can register it cleanly.

### 0.2 Database and jobs

- **Database:** the host chooses the provider. The CLI always uses SQLite; the Api reads `Database:Provider = sqlite | postgres` (SQLite by default). Timestamps are UTC `DateTime`. Rules: [conventions](developer-guide/conventions.md#database).
- **Jobs and runs:** the table is the source of truth. Runs carry an owner and a lease so a restart (or a second CLI process) never marks a live run as interrupted. The Api uses `BackgroundService` + in-memory `Channel<T>`; the CLI runs in-process. Rules: [conventions](developer-guide/conventions.md#runs-and-background-work).

### 0.3 Frontend

- Scaffolded in `frontend/`: Vite 8, TypeScript 6, React 19, pnpm 10, TanStack Router + Query, axios, SignalR,
  shadcn/ui on **Base UI** (no Radix), Tailwind v4, react-hook-form + zod, zustand, xterm.js. English only.
  Conventions: [developer guide](developer-guide/conventions.md#frontend).
- In development, Vite proxies `/api` and `/hubs` (SignalR) to the Api; in production the build (`frontend/dist`) is embedded into the Api assembly (`TimeOps.Api.csproj`, `Extensions/WebUi.cs`), so the platform ships as one container; see `docs/releases.md`.
- API **types are generated from the Api's OpenAPI document** with openapi-typescript; services and hooks are written by hand. CI fails when the generated types are out of date.
- Auth: same-origin cookie auth (ASP.NET Core Identity) on every host, login required; the first run shows a setup page that creates the first `system admin`. CSRF protection: `SameSite=Strict` session cookie plus a `Sec-Fetch-Site: same-origin` check on unsafe methods. Before deploying behind a TLS-terminating proxy: forwarded headers (known proxies) or a forced `Secure` cookie, (a recovery path for a locked-out only admin exists: host command `TimeOps.Api reset-password`, `docs/api/auth.md`); login rate limiting per IP. Three system roles: `system admin` (installation-wide), `admin` and `user` per workspace; checks in every service and user management come later. No external auth server. Auth is never mocked in the frontend; if a single-user "no login" mode is ever needed, it is an Api setting (`Auth:Mode = none`), not a frontend flag. Design: `docs/superpowers/specs/2026-11-09-auth-login-design.md`.
- The UI talks only to the Api. The CLI and the UI never call each other.
- **Server terminal** (done): interactive SSH shell in the browser (`/servers/$serverId/terminal`, SignalR
  `/hubs/terminal`, xterm.js). Sessions live in the Api process: several Api replicas need sticky sessions for the
  hub. Permissions (who may open a shell) and session recording come later. API: `docs/api/terminal.md`.

---

## 1. GitHub authentication & fetching source

### 1.1 Ways users can connect GitHub

You (the app author) **do not need to register anything on GitHub**. Each user creates their own app or token.

| Method | What the user does | Webhook | Notes |
|---|---|---|---|
| **A. GitHub App – Manifest flow** (recommended) | Click "Connect GitHub" → Create → Install | Configured automatically | The app needs a URL the browser can open; webhooks need a public URL |
| **B. GitHub App – manual entry** | Create the app on GitHub themselves, paste App ID + private key + webhook secret | Configured in the app by the user | Use when the app runs internally or the manifest flow isn't wanted |
| **C. Personal Access Token** (fine-grained) | Create a token and paste it in | Must create the webhook on the repo manually, or use polling | Simple, tied to a personal account |
| **D. Deploy key (SSH)** | The app generates a key, the user adds the public key to the repo | Same as above | One key per repo |

### 1.2 Method A – Manifest flow (detailed flow)

1. The UI submits a form `POST https://github.com/settings/apps/new?state=<random>`. For organizations, use `https://github.com/organizations/<org>/settings/apps/new`. The form has a `manifest` field (JSON):
   ```json
   {
     "name": "my-deployer-<random>",
     "url": "https://<app-url>",
     "hook_attributes": { "url": "https://<app-url>/github/webhook" },
     "redirect_url": "https://<app-url>/github/callback",
     "setup_url": "https://<app-url>/github/installed",
     "public": false,
     "default_permissions": { "contents": "read", "metadata": "read" },
     "default_events": ["push"]
   }
   ```
2. GitHub redirects back to `/github/callback?code=XXX&state=...`. **Verify that `state`** matches the value that was sent.
3. The server calls `POST https://api.github.com/app-manifests/{code}/conversions` (no auth required). The response contains: `id` (App ID), `slug`, `client_id`, `client_secret`, `webhook_secret`, `pem` (private key).
4. **Store these values encrypted**.
5. Redirect the user to `https://github.com/apps/<slug>/installations/new` to select repos.
6. GitHub redirects back to `/github/installed?installation_id=...`. Store the `installation_id`.

### 1.3 Method B – Creating a GitHub App manually (user guide)

1. GitHub → **Settings → Developer settings → GitHub Apps → New GitHub App**.
2. Fill in:
   - Homepage URL: the app URL.
   - Webhook URL: `https://<app-url>/github/webhook` (if there is no public URL, uncheck **Active**).
   - Webhook secret: a random string.
   - Permissions → Repository: **Contents: Read**, **Metadata: Read**.
   - Events: **Push**.
   - Where can this app be installed: **Only on this account**.
3. Create → note the **App ID**.
4. **Generate a private key** → download the `.pem` file.
5. **Install App** → select repos. The Installation ID is in the URL (`/installations/<id>`). The app can also discover it via `GET /app/installations`.
6. Paste the App ID, private key and webhook secret into the app.

### 1.4 Getting a token to clone (GitHub App)

1. Sign a **JWT** with the private key: RS256 algorithm, `iss = App ID`, `iat = now - 60s`, `exp ≤ now + 10 minutes`.
2. Call `POST https://api.github.com/app/installations/{installation_id}/access_tokens` with the header `Authorization: Bearer <JWT>`.
3. Receive an **installation token** (expires after 1 hour). Fetch a new token for every build; do not store it long-term.
4. Clone with username `x-access-token` and the token as password, through `TimeOps.Sources` (`SourceCredentials.HttpsToken`):
   the token travels only as a host-scoped `http.extraHeader` in the git process environment, never in the URL.

Every request to the GitHub API must include a `User-Agent` header (Octokit adds it automatically).

### 1.5 Webhook

- Endpoint `POST /github/webhook`.
- **Verify the signature**: header `X-Hub-Signature-256` = `sha256=` + HMAC-SHA256(body, webhook_secret). Compare using `CryptographicOperations.FixedTimeEquals`.
- Header `X-GitHub-Event: push` → read `ref`, `after` (commit SHA) and `repository.full_name`, then create a build job.
- App running internally: use Cloudflare Tunnel so GitHub can reach it, or **poll** for new commits (`GET /repos/{owner}/{repo}/commits/{branch}`).

### 1.6 Step 1 checklist

- [ ] Model for storing GitHub config (App ID, private key, webhook secret, installation id, PAT, deploy key), **encrypted at rest**
- [ ] Controllers: `/github/connect`, `/github/callback`, `/github/installed`, `/github/webhook`
- [ ] Manual entry forms (methods B, C, D)
- [ ] Service that generates the JWT → fetches the installation token
- [x] Engine that fetches a repo by branch, tag or commit SHA into a guarded snapshot: `TimeOps.Sources` (built 2026-11-12,
  `docs/superpowers/specs/2026-11-12-sources-engine-design.md`): git CLI through CliWrap (LibGit2Sharp rejected: no SSH,
  no shallow fetch by SHA), bare-repository cache per workspace + URL, `git archive` snapshots, prune. Shared by deploy
  (charts from Git), CI builds and profiles from Git; replaces the `IGitSourceProvider` / `Infra/Git` clone adapter idea
  (Infra keeps only provider-specific parts: GitHub App tokens, webhooks)
- [x] CI: a build checks out a `SourceSnapshot` and sends its directory to BuildKit as the build context (built
  2026-12-12: a tar.gz on the SSH command's stdin, `docker buildx build -`); the host never clones, so tokens never
  reach it. Still open: `CheckoutOptions.Submodules`, `Lfs`, `HistoryDepth` (reserved in the contract, `NotSupported` today)
- [ ] Webhook signature verification
- [x] Clean up after the build: `SourceSnapshot.DisposeAsync` + `ISourceCache.PruneAsync` (abandoned work dirs, old / oversized cache)

---

## 2. Building Docker images with BuildKit (Dockerfile first)

### 2.1 Choosing the build tool

| Environment | Tool | Called from C# |
|---|---|---|
| Server with Docker | `docker buildx build`, i.e. the BuildKit built into Docker | CLI via CliWrap |
| k3s / k8s (no Docker) | `buildkitd` (rootless) + the `buildctl` client | `buildctl` CLI, or create a Kubernetes Job |

**Do not use `Docker.DotNet.ImageBuildAsync` for building.** That API goes through the legacy builder and does not fully support BuildKit (cache mounts, secrets, multi-platform). Container management uses the docker CLI over SSH (step 4.1), not Docker.DotNet either.

### 2.2 Build command – Docker mode

```bash
docker buildx build \
  --file src/Api/Dockerfile \
  --tag <registry>/<image>:<tag> \
  --cache-from type=registry,ref=<registry>/<image>:buildcache \
  --cache-to   type=registry,ref=<registry>/<image>:buildcache,mode=max \
  --push \
  --progress plain \
  <context-dir>
```

- To build without pushing yet: replace `--push` with `--load` (loads the image into local Docker).
- Multi-architecture builds: add `--platform linux/amd64,linux/arm64`. This option requires the `docker-container` builder (`docker buildx create --use`).

### 2.3 Build command – standalone BuildKit (k3s/k8s)

```bash
buildctl --addr tcp://buildkitd.build.svc:1234 build \
  --frontend dockerfile.v0 \
  --local context=<context-dir> \
  --local dockerfile=<dir-containing-Dockerfile> \
  --opt filename=Dockerfile \
  --output type=image,name=<registry>/<image>:<tag>,push=true \
  --export-cache type=registry,ref=<registry>/<image>:buildcache,mode=max \
  --import-cache type=registry,ref=<registry>/<image>:buildcache
```

### 2.4 Sample code (CliWrap)

```csharp
public class DockerBuildxImageBuilder(ILogger<DockerBuildxImageBuilder> log) : IImageBuilder
{
    public async Task<string> BuildAsync(BuildRequest req, CancellationToken ct)
    {
        var result = await Cli.Wrap("docker")
            .WithArguments(a => a
                .Add("buildx").Add("build")
                .Add("--file").Add(req.DockerfilePath)
                .Add("--tag").Add(req.ImageTag)
                .Add("--progress").Add("plain")
                .Add(req.Push ? "--push" : "--load")
                .Add(req.ContextPath))
            .WithWorkingDirectory(req.ContextPath)
            .WithStandardOutputPipe(PipeTarget.ToDelegate(l => log.LogInformation("{Line}", l)))
            .WithStandardErrorPipe(PipeTarget.ToDelegate(l => log.LogInformation("{Line}", l))) // BuildKit writes progress to stderr
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .ExecuteAsync(ct);
        return req.ImageTag;
    }
}
```

Push each log line to the UI via SignalR to watch the build in realtime.

### 2.5 Step 2 checklist

Built 2026-12-12 as the engine `TimeOps.Builds` (`ImageBuilder` over `IBuildShell`, no NuGet) and the Builds feature,
which reaches sources and hosts only through its ports (`IBuildSources`, `IBuildHosts`), not the `IImageBuilder` /
`Platform:Mode` sketch above. Specs: `2026-12-12-builds-engine-design.md`, `2026-12-12-builds-design.md`.

- [x] `BuildRequest` with context path, Dockerfile path, image tag, push/load, build args, secrets, registry login
- [x] Docker mode: `docker buildx build` over SSH (default docker driver), context and script on stdin
- [ ] Kubernetes mode (`buildctl` or Job)
- [x] Realtime log streaming (SignalR `/hubs/builds`)
- [x] Build timeout and cancellation (TERM to docker on the host)
- [x] Tag images by **commit SHA** by default (directories: `latest`); a version tag is typed in the form
- [x] Store build history: commit, tag, time, status, log (`build_runs`, `build_run_logs`)
- [ ] Cache ref, build args and secrets in the form, push to a registry

---

## 3. Pushing images to a registry

### 3.1 Choosing a registry

- **Docker Hub**: readily available, has pull rate limits.
- **GitHub Container Registry (ghcr.io)**: convenient alongside GitHub. Requires a token with `write:packages` scope (classic PAT).
- **Self-hosted**: `registry:2` (Distribution) or **Harbor** running in k3s.

### 3.2 Registry login

- Docker mode: run `docker login <registry> -u <user> --password-stdin` once on the host (pass the password via **stdin**, never on the command line). Credentials are stored in `~/.docker/config.json`.
- BuildKit in k8s: create a Secret from `config.json` and mount it into the buildkitd pod at `/home/user/.docker/config.json` (rootless).
  ```bash
  kubectl -n build create secret generic registry-auth \
    --from-file=config.json=$HOME/.docker/config.json
  ```
- Cluster image pulls: create `imagePullSecrets` (type `kubernetes.io/dockerconfigjson`) in the namespace where the app runs.

### 3.3 Step 3 checklist

- [ ] Registry config (URL, user, password/token), **encrypted at rest**
- [ ] Docker mode: `docker login` via stdin
- [ ] K8s mode: `registry-auth` Secret for buildkitd and `imagePullSecrets` for apps
- [ ] Build cache via the registry (`:buildcache`)
- [ ] (Optional) clean up old tags on the registry

---

## 4. Deploy (later)

### Terminology (decided 2026-11-10)

| Term | Meaning | When |
|---|---|---|
| **Application** (the usual GitOps term) | What runs on a cluster: cluster + namespace + chart (or plain YAML) + values. C# `App` (an `Application` class would clash with the `TimeOps.Application` namespace); API/UI/tables `applications` | now (`docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`) |
| **Application run** | One plan / apply / uninstall of an application, with its log and a snapshot of what it ran. C# `AppRun` | now |
| **Release** (the usual CI/CD term) | A **version**: pick a project → Docker build → tag → deploy it to one or more applications | later |
| **Environment** (the usual deploy-tool term) | A stage of a workspace, named freely (`dev`, `prod`, `N8n dev env`), ordered; each application picks one. Promotion moves a **version** to the next environment, never its configuration | next (decided 2026-11-13, `docs/application-delivery.md`) |


### 4.1 Docker target

- **Docker CLI over SSH** (decided 2026-12-04, `docs/superpowers/specs/2026-12-04-docker-target-design.md`): SSH.NET
  with the pinned host key, fixed scripts with values as base64-encoded variables (no Docker.DotNet: it would need the
  Docker API exposed over TCP, which has no auth). Engine `TimeOps.Docker`; Docker hosts and Docker applications in
  tables of their own. Phase 1 (compose YAML, plan / apply / uninstall runs, plan = `compose up --dry-run`) built
  2026-12-04. Phase 2: secrets (`docs/superpowers/specs/2026-12-04-docker-secrets-design.md`: 2a references and
  attached groups, 2b Docker host scopes and save and apply), then environments (level 1 built 2026-12-09:
  `docs/superpowers/specs/2026-12-09-docker-app-environments-design.md`), Git source; phase 3: images from
  releases, Swarm. Templates (form instead of a compose file, PostgreSQL first:
  `docs/superpowers/specs/2026-12-04-docker-templates-design.md`) built 2026-12-04; container ports, the connection
  block, MySQL / Redis / MongoDB templates, last run and "needs apply" (configuration versions), and the new Docker
  app pages built 2026-12-05.
- **Docker API over SSH** (decided 2026-12-05, `docs/superpowers/specs/2026-12-05-docker-container-exec-design.md`): the
  Docker API is used through `docker system dial-stdio` on the host's SSH session (the daemon's unix socket, never TCP:
  the reason against Docker.DotNet stays). First for container shells (Docker app Exec tab, built 2026-12-05); later
  container stats / events / inspect and images for Docker host pages. Compose (plan, apply, uninstall) stays on scripts.
- Reverse proxy and domains: **Traefik** as a system Docker app per Docker host, **file provider only** (no
  `docker.sock`, no labels), ACME HTTP-01 certificates: see "Domains and certificates (decided 2026-12-05)" above and
  `docs/superpowers/specs/2026-12-05-docker-domains-design.md`.
- Rollback: keep the previous tag and redeploy using it.
- **Agentless** (decided 2026-12-04): container state is pulled over SSH (`docker compose ps
  --format json`, `docker events` while a detail page is open), never pushed by an agent on the server (no
  monitoring container on every server; TimeOps does not install one).

### 4.2 Kubernetes target

- Use **KubernetesClient**: inside the cluster use `KubernetesClientConfiguration.InClusterConfig()`, outside the cluster use a kubeconfig.
- Self-managed apps: generate Deployment, Service and Ingress from `AppSpec`, then apply (server-side apply).
- Apps with existing Kustomize or Helm: call the CLI `kubectl kustomize <path>` or `helm upgrade --install ...`.
- Changing the image: patch `spec.template.spec.containers[].image`, then watch the rollout (`status.updatedReplicas`, `availableReplicas`).
- Restart: patch the `kubectl.kubernetes.io/restartedAt` annotation on the pod template.
- RBAC: grant permissions only in the namespaces the app manages.

**Status (2026-11-10):** steps 1–3 of the Kubernetes target are built (`docs/kubernetes.md`): clusters from a k3s
server, applications (Helm repo, OCI, plain YAML) with plan / apply / uninstall
runs through `TimeOps.Kubernetes` (`helm template` + server-side apply, ownership labels, prune, hooks, health,
generated-secret preservation). Clusters can also be **imported from a kubeconfig** (desktop Kubernetes IDE style, direct connection;
`docs/superpowers/specs/2026-11-10-kubeconfig-import-design.md`). **Cluster resources** are built (2026-11-11,
`docs/superpowers/specs/2026-11-11-cluster-resources-design.md`): Kubernetes IDE style pages for nodes, namespaces, events,
workloads, network, config and storage; YAML edit, delete (single and bulk, uid-checked), scale, restart,
pod logs; Secret detail with audited reveal and edit; ConfigMap detail with per-key edit (2026-11-22); pod shell (exec, fixed bottom panel, audited); polling. With it, server clusters
switched to a **direct connection** (k3s kubeconfig read over SSH once, stored encrypted; the SSH tunnel is kept for
later). Application delivery gaps compared with GitOps tools, and their order: `docs/application-delivery.md`.
Next: watch (realtime), port-forward, CRDs, permissions per role, an SSH tunnel for clusters whose
API port is closed, charts from Git, releases. **Variable groups** are built (2026-11-12, `docs/superpowers/specs/2026-11-12-secret-groups-design.md`): secrets in groups, applications attach groups in order (last wins), scopes per group; named "secret groups" until 2026-12-20, when they took variables too and were renamed `variable_groups` (tables, code, API). **Workspace secrets** are built (2026-11-11,
`docs/superpowers/specs/2026-11-11-workspace-secrets-design.md`): `${{ secrets.NAME }}` in values / Secret
`stringData`, a managed Secret, store values replace cluster values, checksum rollout, leak warnings, masking, "save
and apply" per cluster in sequence. Next for secrets: an external store (Key Vault via External Secrets Operator).
**Helm hooks as Helm** (2026-12-02, `docs/kubernetes.md` "Helm hooks"): install hooks on the first successful apply,
upgrade hooks afterwards; delete, rollback, test and unknown hooks never applied as objects (a `pre-delete` cleanup job
used to run on every apply); `hook-delete-policy` and `helm.sh/resource-policy: keep` honored. Next for hooks, in
order: run `pre-delete` / `post-delete` on uninstall (timeout, "uninstall without hooks" escape, the confirmation
names the cleanup jobs); a "Run chart tests" action for `test` hooks; rendering later applies with
`helm template --is-upgrade` (safe only with `resource-policy: keep`, which it now is). The bullets above are the original sketch; where they differ (no `helm upgrade --install`,
no `InClusterConfig`), `docs/kubernetes.md` is the decision.

### 4.3 Step 4 checklist

- [ ] Shared `AppSpec`: name, image, replicas, port, domain, env, secrets, volumes, health check
- [ ] `DockerTarget`
- [ ] `KubernetesTarget`
- [ ] Rollout tracking, logs, restart, rollback
- [ ] Deploy history

---

## 5. Server provisioning: core engine (phase 1)

### 5.1 What it is

The user points TimeOps at servers (IP, SSH user, SSH key) and it brings them to a known state over SSH: k3s
installed, firewall open, SSH hardened. The manual steps in section 6 are exactly what this automates.

| Term | Meaning | Typical tool | TimeOps |
|---|---|---|---|
| Infrastructure provisioning | Create the machine itself (VM, network, DNS) through a cloud API | Infrastructure-as-code tools | Not now: users buy VPSs by hand |
| **Configuration management** | Install and configure software on a machine that already exists | Agentless or agent-based configuration-management tools | **This section** |
| GitOps | Git is the source of truth; an agent in the cluster keeps syncing it | GitOps controllers | Not in scope |

TimeOps does **agentless configuration management over SSH** (nothing is installed on the server beforehand). Ideas
taken from existing configuration-management tools:

- **Desired state + idempotency**: every step *checks* whether the change is needed, *applies* it only if needed,
  then *verifies*. A second run changes nothing and reports `ok` instead of `changed` (*converge*).
- **Facts**: before any step, gather OS, version, architecture, installed k3s/Docker version.
- **Inventory**: the servers and their roles (`cluster.yaml` + the database).
- **Role / playbook**: here a **profile** (one machine, like a role) and a **playbook** (profiles across
  machines in order). A **plan** is a dry-run (`--check`).

Full concept mapping (with what is built), the profile YAML format and how a step runs: [docs/provisioning.md](provisioning.md).

### 5.2 Approach: own engine, not an existing tool

| Option | Pros | Cons |
|---|---|---|
| Run an existing configuration-management tool | Huge module library | Python + that tool on the user's machine or in the image; output parsing; weak streaming and cancellation |
| **Own engine over SSH.NET (chosen)** | No extra runtime; one binary; logs stream to terminal or SignalR | Only the steps we write |

The engine lives in **`TimeOps.Provisioning`**, a project with no database, ASP.NET or Wolverine reference. It
is used by:

- **The platform** (phase 1): provisioning from the API/React UI, wrapped in a job; shipped as one container image.
- **The CLI** (later): offline, from the user's terminal.

Hosts plug in through interfaces that the engine defines:

| Interface | CLI | Platform |
|---|---|---|
| `IRemoteShell` (run, sudo, upload) | SSH.NET (inside the engine) | same |
| SSH credential | path to a key file (`~/.ssh/id_ed25519`), **never copied** | key encrypted with Data Protection |
| `IHostKeyStore` (pinned fingerprints) | SQLite (`~/.timeops/timeops.db`) | SQLite or Postgres |
| `IProvisionReporter` (step events) | terminal (Spectre.Console) + DB | SignalR + DB |

### 5.3 Profiles and playbooks are YAML data

Profiles are data, not C#. Built-in profiles are embedded in
`TimeOps.Provisioning`; users may add their own. Parsing is strict: unknown keys are errors, and a broken built-in
profile fails startup.

```yaml
# k3s-server.yaml (built-in profile, one machine)
apiVersion: timeops/v1
kind: Profile
metadata:
  name: k3s-server
spec:
  supports:
    os: [ubuntu, debian]
    arch: [amd64, arm64]
  inputs:
    version: { type: string, required: true }        # pinned k3s version
  steps:
    - name: Allow SSH before enabling the firewall
      check: ufw status | grep -qE '^22/tcp +ALLOW'
      run: ufw allow 22/tcp
      become: true
    - name: Install k3s
      check: k3s --version | grep -qF "$TIMEOPS_INPUT_VERSION"
      run: curl -sfL https://get.k3s.io | INSTALL_K3S_VERSION="$TIMEOPS_INPUT_VERSION" sh -s - server
      become: true
    - name: Read node token
      run: cat /var/lib/rancher/k3s/server/node-token
      become: true
      output: node_token                               # used by k3s-agent in phase "multi-node"
      sensitive: true                                  # never logged or stored in plain text
```

Step rules:

- `check` exit code `0` = already in the desired state (skip, `ok`). Otherwise run `run`/`upload`, then run
  `check` again, which must now pass (`changed`), or the step `failed`.
- `become: true` runs the step with `sudo` (`NOPASSWD`, or a password sent on stdin with `sudo -S`, never logged).
- Inputs reach commands only as **environment variables** (`TIMEOPS_INPUT_*`), never by string concatenation.
- `output` captures stdout as a variable for later steps or other machines; `sensitive` masks it everywhere.
- Steps that can cut the connection (firewall, SSH config) set `verifyConnectivity: true`: after the step the
  engine opens a **new** SSH connection and fails the run if it cannot.

The user's **desired state** is a cluster file, committed to their own git repository:

```yaml
# cluster.yaml
apiVersion: timeops/v1
kind: Cluster
metadata:
  name: home
spec:
  distribution: k3s                 # k8s (kubeadm) later
  version: v1.31.x+k3s1             # pin a real version
  nodes:
    - host: 1.2.3.4
      user: deploy
      key: ~/.ssh/id_ed25519
      role: server                  # phase 1: exactly one node
```

The file is the desired state; the database holds the observed state and history (servers, facts, pinned host
keys, runs and step results), like the state file of infrastructure-as-code tools.

### 5.4 CLI (later)

The platform (Api + React) comes first; the CLI below is the same feature from a terminal.

```bash
timeops cluster apply -f cluster.yaml --check   # dry-run: what would change
timeops cluster apply -f cluster.yaml           # converge
timeops cluster kubeconfig home                 # fetch k3s.yaml, rewrite the server address, merge into ~/.kube/config
timeops server add 1.2.3.4 --user deploy --key ~/.ssh/id_ed25519   # pin host key, gather facts
timeops server list | facts <host>
timeops run list | show <id>
```

- Distribution: self-contained single-file binary per OS/arch on GitHub Releases + `deploy/install/install.sh`.
  Native AOT is not a goal (EF Core).
- State: SQLite at `~/.timeops/timeops.db`, migrated on start. No Postgres in the CLI.
- Commands resolve the same Application services as the Api from DI.
- Ctrl+C cancels the run cleanly (`Cancelled`).

### 5.5 Design in the codebase

- `TimeOps.Provisioning`: `Abstractions/` (interfaces above, `IProvisionEngine`), `Profiles/` (model + strict
  YAML parser), `Engine/` (step runner, playbook executor with outputs), `Ssh/` (SSH.NET shell), `Data/Profiles/`
  (embedded built-in profiles).
- Domain: `Server` (host, port, user, `CredentialRef` = `file:<path>` in the CLI or encrypted in the platform,
  pinned host key fingerprint, last facts), `Cluster`, `ClusterNode` (role), `ProvisionRun` (owner, lease, status)
  and `ProvisionRunStep` (`ok` / `changed` / `failed` / `skipped`, masked output, duration).
- Application: services (`IServerService.AddAsync`, `IClusterProvisioningService.ApplyAsync`, `IRunService.GetAsync`, …) call the engine and persist step events through a
  reporter wrapper.
- Concurrency: one `apply` per cluster at a time; a second one fails with "cluster `home` is being applied by
  another process". Interrupted runs are detected by expired leases, never by status alone.

### 5.6 Security

- The CLI never stores private keys, only their path. The platform encrypts keys with Data Protection.
- **Host key pinning**: store the fingerprint on first connect (shown to the user to confirm); refuse to connect
  if it changes later.
- Commands are fixed in profiles; user input is passed as environment variables only (the interactive terminal is
  the exception: the user drives the PTY, TimeOps builds no command from it).
- Prefer a dedicated user with `sudo` over `root`. Disable SSH password login only after a key login succeeded.

### 5.7 Expansion plan

The model supports N nodes from the start; phase 1 only accepts one `server` node.

| Stage | Scope | Engine needs |
|---|---|---|
| **Phase 1** | k3s single node (server, schedulable) | step outputs (already used for `node_token`) |
| Multi-node | k3s agents | playbook across servers: server first → pass `node_token` → agents in parallel |
| HA | 3 k3s servers, embedded etcd (`--cluster-init`) | ordered joins |
| k8s | `distribution: k8s` via kubeadm (containerd, swap, sysctl, CNI) | only new profiles and playbooks |

### 5.8 Phase 1 checklist

- [x] `TimeOps.Provisioning`: profile model, strict YAML parser, built-in profile loading (playbooks across servers: later)
- [ ] `IRemoteShell` on SSH.NET: run, sudo, upload, timeout, cancellation, host key pinning (done: connect with password/key, run, timeout, pinning — `ISshConnector`; interactive PTY terminal; sudo and upload remain)
- [x] Facts gathering (OS, version, arch, k3s/Docker version) + metrics sampling (servers, `docs/api/servers.md`)
- [x] Step engine: check → apply → verify, outputs, sensitive masking, `verifyConnectivity`, dry-run (no `upload` yet)
- [ ] Domain + EF model for servers, clusters, runs (SQLite migrations; Postgres migrations kept in sync)
- [ ] Services: add server, apply cluster, get run; run leases and per-cluster lock
- [ ] Api: provisioning endpoints, runs as jobs, SignalR `/hubs/runs`, OpenAPI document, local mode (127.0.0.1, per-launch token, `Host`/`Origin` check)
- [ ] React: servers, clusters, Apply, realtime run log (xterm.js)
- [ ] Profiles: `base` (packages, ufw; ssh hardening later), `k3s-server` — written, not yet verified on a real VM (`hello` is)
- [ ] E2E test on a real VM (Multipass/Lima)

---

### 5.9 User-written profiles and modules

Part A (modules in the engine) is **done** (2026-11-10): `shell`, `package`, `copy`, `ufw`; step keys `changedWhen`,
`retries`, `delaySeconds`; built-in profiles rewritten; the UI starts runs with Plan and applies a finished plan.
Reference: `docs/provisioning.md`. Part B is **done** too: templates API (list + detail), workspace profiles in the
database (Add from a template, edit YAML in a Sheet with CodeMirror, save/delete), runs started from YAML with a stored
snapshot (`docs/api/profiles.md`). Helm modules **done** (2026-11-10): `helm` and `helm_repository` (the
common module names and aliases, a subset of arguments) and the `helm-cli` profile. Still open: permissions for editing/running profiles (RBAC), a cloud template
catalog, import from Git, version history of a profile.

Decided 2026-11-10: users will write their own profiles. The format stays **TimeOps's own** (`kind: Profile`; it does
not read other tools' YAML), but **modules follow the common module names and parameters** (`package`, `service`, `file`/`copy`,
`user`, `lineinfile`, `ufw`, …), so porting an existing role is mostly copying its tasks and renaming a few keys.

- A step is either a **module** (idempotency built in: no `check`) or **shell** (`check` + `run`, as today); one
  profile mixes both. The profile author chooses per step; the person running it only gives inputs.
- A shell step without `check` runs every time and reports `changed`: validation warns (does not block), as
  linters do for a command without `changed_when`.
- Modules are engine code in `TimeOps.Provisioning` (one class per module, still agentless: shell commands under the
  hood), never C# per profile. Order: `file`/`upload` (config files) → `package` (apt) → `service` (systemd) → the rest
  when profiles need them. Until then, a small embedded shell helper library may shorten shell checks.
- Also needed: storing user profiles per workspace (versioned, or from Git), permissions for writing/running them (a
  profile runs shell as root), a YAML editor with strict validation and lint in the UI.
- Mapping and format: `docs/provisioning.md`.

---

## 6. Environment setup

### 6.1 Docker-only server (Ubuntu)

1. Install Docker from the official repo (includes `docker-buildx-plugin` and `docker-compose-plugin`):
   ```bash
   curl -fsSL https://get.docker.com | sh
   ```
2. Verify:
   ```bash
   docker version          # Engine >= 23 uses BuildKit by default
   docker buildx version
   docker compose version
   ```
   If installed from Ubuntu's `docker.io` package and buildx is missing: `sudo apt install docker-buildx`.
3. Log in to the registry: `docker login`.
4. Ways to run the Deployer app:
   - **Container** (docker compose): must mount `/var/run/docker.sock`, which means the app **has root access to the host**. The UI and API must be tightly protected.
   - **systemd service**: install the .NET runtime, add `Microsoft.Extensions.Hosting.Systemd` and call `builder.Host.UseSystemd()`. The user running the service must be in the `docker` group.
5. Periodic cleanup: `docker builder prune`, `docker image prune` (schedule via cron or as a job inside the app).
6. Open ports 80/443 for the reverse proxy. GitHub webhooks need a public URL or Cloudflare Tunnel.

### 6.2 k3s / k8s

k3s uses **containerd** and has no Docker, so **buildkitd must be run separately** (as a pod, not installed on the host).

1. Dedicated namespace for builds:
   ```bash
   kubectl create namespace build
   ```
2. Deploy **rootless buildkitd** (replace `rootless` with a pinned tag, e.g. `v0.x.y-rootless`):
   ```yaml
   apiVersion: apps/v1
   kind: Deployment
   metadata:
     name: buildkitd
     namespace: build
   spec:
     replicas: 1
     selector:
       matchLabels: { app: buildkitd }
     template:
       metadata:
         labels: { app: buildkitd }
       spec:
         containers:
           - name: buildkitd
             image: moby/buildkit:rootless
             args:
               - --addr
               - unix:///run/user/1000/buildkit/buildkitd.sock
               - --addr
               - tcp://0.0.0.0:1234
               - --oci-worker-no-process-sandbox
             securityContext:
               runAsUser: 1000
               runAsGroup: 1000
               seccompProfile: { type: Unconfined }
               appArmorProfile: { type: Unconfined }   # k8s >= 1.30; older versions use the annotation container.apparmor.security.beta.kubernetes.io/buildkitd: unconfined
             ports:
               - containerPort: 1234
             volumeMounts:
               - name: cache
                 mountPath: /home/user/.local/share/buildkit
               - name: registry-auth
                 mountPath: /home/user/.docker
                 readOnly: true
         volumes:
           - name: cache
             emptyDir: {}
           - name: registry-auth
             secret:
               secretName: registry-auth
   ---
   apiVersion: v1
   kind: Service
   metadata:
     name: buildkitd
     namespace: build
   spec:
     selector: { app: buildkitd }
     ports:
       - port: 1234
         targetPort: 1234
   ```
   - TCP port 1234 has **no authentication**. Keep it inside the cluster, add a NetworkPolicy that only allows the Builder to access it, or enable mTLS (`--tlscacert/--tlscert/--tlskey`).
   - Instead of running it permanently, you can create a **Job** per build using `buildctl-daemonless.sh` (same image). In that case no Deployment is needed, but caching must go through the registry.
3. The C# Builder image must include **`buildctl`**: download the binary from the `moby/buildkit` GitHub releases and copy it in the Builder's Dockerfile.
4. The `registry-auth` Secret (section 3.2) and `imagePullSecrets` for the app namespace.
5. RBAC for the Deployer: ServiceAccount, Role/RoleBinding on the app namespace (deployments, services, ingresses, pods, pods/log, secrets, configmaps). If using Kaniko/BuildKit Jobs, also grant permission to create `jobs` in the `build` namespace.
6. An existing Traefik and Cloudflare Tunnel can be reused to receive GitHub webhooks.

---

## 7. .NET libraries used

| Purpose | Package (NuGet) | Notes |
|---|---|---|
| GitHub REST API | **Octokit** | Fetch repos, branches, commits, installations |
| JWT signing for GitHub App | **GitHubJwt** or **System.IdentityModel.Tokens.Jwt** | RS256 with the `.pem` private key (`RSA.ImportFromPem`) |
| Webhook signature | `System.Security.Cryptography` (built-in) | `HMACSHA256` + `FixedTimeEquals` |
| Git clone | **git CLI** via CliWrap in `TimeOps.Sources` (decided 2026-11-12) | LibGit2Sharp rejected: no SSH in its builds, no shallow fetch by SHA. Isolated environment (no machine config, no prompts, no helpers); token only as a host-scoped `http.extraHeader` in env. SSH deploy keys later with pinned known hosts (never `accept-new`) |
| Running CLIs (docker, buildctl, git, kubectl, helm) | **CliWrap** | Stream stdout/stderr, cancellation, exit code validation |
| Docker container management | **docker CLI over SSH** (`TimeOps.Docker`) | Containers, status (decided 2026-12-04; not Docker.DotNet) |
| Kubernetes API | **KubernetesClient** | Official library, supports watch, logs, patch |
| SSH to other servers | **SSH.NET** | Server provisioning (`IRemoteShell`) and deploying to remote Docker servers |
| Realtime logs to the UI | **Microsoft.AspNetCore.SignalR** | Built into ASP.NET Core |
| Encrypting secrets at rest | **Microsoft.AspNetCore.DataProtection** | Built-in; remember to persist keys durably (volume) |
| Running as systemd | **Microsoft.Extensions.Hosting.Systemd** | `UseSystemd()` |
| Background jobs | Built-in `BackgroundService` + `System.Threading.Channels` | Build/deploy queue; DB table is the source of truth |
| Database | **Microsoft.EntityFrameworkCore.Sqlite**, **Npgsql.EntityFrameworkCore.PostgreSQL** | CLI: SQLite only. Api: `Database:Provider` |
| Use-case results and validation | **FluentResults**, **FluentValidation** | Explicit validation at the top of each service method; no mediator library |
| DI scanning | **Scrutor** | Services and repositories registered by convention; mappings are hand-written (`XxxMappings`) |
| Profiles and playbooks | **YamlDotNet** | Strict parsing: unknown keys are errors |
| CLI | **System.CommandLine**, **Spectre.Console** | Commands, terminal output |

Packages are added only when the code that needs them is written. Versions are pinned centrally in
`backend/Directory.Packages.props`.

---

## 8. Suggested implementation order

**Phase 1 – engine + Api + React**

1. **Scaffold** (done): `backend/` solution with project references only; `frontend/` with the full stack; `deploy/` placeholder.
2. **Engine**: profile model, YAML parser, `IRemoteShell` on SSH.NET, step engine, facts.
3. **Persistence**: domain + EF model, SQLite and Postgres migrations, run leases.
4. **Api host**: SQLite default + Postgres switch, provisioning endpoints, runs as jobs, SignalR logs, OpenAPI, local mode.
5. **React**: generated types, servers/clusters pages, Apply, realtime run log.
6. **Profiles**: `base`, `k3s-server`; E2E on a VM.

**Phase 2 – desktop app**: ~~Tauri v2 shell with the Api as sidecar~~, **dropped 2026-12-19**. A PaaS has to run all
the time (deploys, health checks, scheduled work, webhooks); a desktop app stops with the laptop, and self-hosted
platforms ship as a server install. The design stays in `docs/superpowers/specs/2026-11-27-desktop-app-design.md`, the
code in git history (last in commit `932f8b6`). **Windows** is not planned either: TimeOps runs on Linux servers
(`TimeOps.Sources` refuses Windows; `HelmTemplateRenderer` uses `UnixCreateMode`).

**Phase 3 – platform features**

7. **Git auth + clone**: PAT first (easiest to test), then manually entered GitHub App, finally the Manifest flow and webhooks.
8. **Build in Docker mode**: `docker buildx build --load`, able to run the image locally.
9. **Push to registry**: `docker login`, `--push`, registry cache, tag by SHA or version.
10. **BuildKit in k3s**: rootless buildkitd, `BuildKitImageBuilder`.
11. **Docker deploy target**: docker compose over SSH on provisioned servers (`TimeOps.Docker`, phase 1 built 2026-12-04).
12. **Kubernetes deploy target**: KubernetesClient, rollout, rollback.
13. **Security**: server-mode login, minimal RBAC, NetworkPolicy for buildkitd, workspace cleanup.

**Later** – `timeops` CLI (section 5.4); k3s multi-node, HA, k8s (section 5.7).

**Status (2026-11-13).** Phase 1 steps 1–6 are built. From phase 3: Git over HTTPS (credential library: the PAT part of item 7
) and the Kubernetes deploy target (item 12, as Helm / YAML applications with plan / apply runs). Not started:
GitHub App and webhooks (rest of 7), builds and registries (8–10), the Docker target (11), RBAC per workspace (13).

**Next, in order** (each item gets a spec and plan before code; menu entries switch from Soon when they ship):

1. ~~**Environments** (level 1)~~ built 2026-11-13 (`docs/superpowers/specs/2026-11-13-environments-design.md`).
2. ~~**Audit log page**~~ built 2026-11-13 (`docs/api/audit.md`).
3. ~~**Backups**~~ dropped 2026-11-15 (see "Backups (decided 2026-11-15)"): walkthroughs for Velero / CNPG backups
   instead, Velero in the Catalog later.
4. **Registries + Builds (CI)**: `registry` credentials, then §2–3 with webhooks.
5. **Promotion** (environments level 2): promote a version from one environment to the next.
6. **Notifications**, then **Monitoring / Alerts**; **Domains / Certificates**; **Catalog**.

---

## 9. Security notes

- Never commit secrets (GitHub private key, PAT, registry password) to git. Encrypt them at rest.
- Installation tokens are used for a single build only and must never be logged (mask the token in the clone URL when logging).
- Mounting `docker.sock` is equivalent to root access on the host.
- buildkitd TCP has no auth: expose it only inside the cluster, with a NetworkPolicy or mTLS.
- Verify `state` in the Manifest flow and the webhook signature.
- Build args are not the place to pass secrets. Use BuildKit's `--secret` (`RUN --mount=type=secret`).
- SSH keys: the CLI stores only their path; the platform encrypts them at rest. Host key fingerprints are pinned; user input never goes into a shell command string.
- Data Protection's key ring is encrypted with a master key from configuration (`Encryption:MasterKey`, built
  2026-11-23: `docs/superpowers/specs/2026-11-23-master-key-design.md`, phase 1).

### 9.1 Security backlog (not started)

| Item | When to do it | What is decided |
|---|---|---|
| **Master key rotation** (phase 2 of the master key spec) | After the beta (decided 2026-12-20: not a condition for letting other people use TimeOps), or as soon as a master key may have leaked. Not needed for a development install that can be reinstalled (delete the database, new key) | Host command `TimeOps.Api rotate-master-key --new-key-file <path>` (like `reset-password`, never an endpoint), run with the **old** key configured: decrypt every `data_protection_keys` row with the old key (all must succeed, else nothing is written), encrypt with the new one, one transaction; refuse a new key equal to the old; audit with both key ids only. Then the operator swaps the configuration (Docker variable / file, Kubernetes Secret `timeops-master-key`) and restarts. Stored secrets (`dp1`) are untouched. Backups taken before still need the old key: keep it until they expire. Tests on SQLite and Postgres (start with the new key reads secrets, the old key is refused, bad arguments); a user-guide page like `reset-password.md`. Estimate: 1–2 h with an agent |
| Master key from a KMS / Vault | A cloud install that has a KMS | A new `IMasterKeySource` implementation; nothing else changes |
