# TimeOps

[![Release](https://github.com/time-forge/TimeOps/actions/workflows/release.yml/badge.svg?event=release)](https://github.com/time-forge/TimeOps/actions/workflows/release.yml)
![Line coverage](https://github.com/time-forge/TimeOps/raw/badges/badge_linecoverage.svg)
![Branch coverage](https://github.com/time-forge/TimeOps/raw/badges/badge_branchcoverage.svg)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

**TimeOps is an open-source, self-hosted platform that takes a bare server all the way to running applications:
provision it over SSH, deploy to Docker, or grow into Kubernetes, all from one UI.**

Start with one Docker host and a template. When you outgrow it, TimeOps installs k3s on your server and keeps the
same workspaces, environments, secrets and credentials. No agent on your servers, no Docker socket in your proxy,
Apache-2.0 with no proprietary parts.

> [!WARNING]
> **TimeOps is in development and has no stable release yet.** The [releases](https://github.com/time-forge/TimeOps/releases) are
> development versions (`v0.1.0-dev.N`): features can still change or break between them. TimeOps holds the keys to your
> servers, so try it on servers you can afford to lose, not in production, and
> [back up its database](docs/user-guide/backup.md) before every update. Bug reports and feedback are welcome in
> [Issues](https://github.com/time-forge/TimeOps/issues).

<!-- Screenshots: Overview, Docker app, Kubernetes application tree, Provisioning run (light / dark). -->

## Why TimeOps

- **From a bare server, not from a ready cluster.** Provisioning profiles install Docker, k3s and Helm and set up
  the firewall, step by step (`check` → `run` → re-check), so a run can be repeated safely.
- **Docker and Kubernetes in one model.** One set of environments, variable groups and credentials serves both
  runtimes. Move up to Kubernetes without changing tools.
- **Agentless.** TimeOps reaches servers over SSH and clusters through their API. Nothing calls back, so TimeOps can
  run behind NAT, and no extra root container runs on each server.
- **Secure by design.** The proxy reads its routes from files and never mounts the Docker socket. User input never
  reaches a shell by string concatenation. Secrets are encrypted with a master key the database does not hold. The
  security plan is public: [docs/security.md](docs/security.md).

## Features

| Area | What you get |
|---|---|
| **Provisioning** | Servers over SSH with pinned host keys; YAML profiles (base packages and firewall, Docker, k3s, Helm CLI, and their uninstall); repeatable runs with live logs; a browser terminal on every server |
| **Docker** | Docker hosts, apps from a compose file or from 43 templates (PostgreSQL, MySQL, Redis, n8n, WordPress, Gitea, Keycloak, Grafana…); plan / apply; resource limits; containers, images and volumes per host |
| **Domains & HTTPS** | One Traefik proxy per Docker host (file provider, no socket); domains apart from apps, applied at once without a restart; Let's Encrypt |
| **Kubernetes** | Applications from Helm repositories, OCI charts, plain YAML or Git; plan / apply / uninstall with server-side apply; live resource tree, health, events, pod logs and a pod terminal |
| **Cluster management** | Create a k3s cluster on your server, or import any cluster by kubeconfig (stored encrypted); several clusters per workspace; nodes, namespaces and resources at a glance |
| **Builds** | BuildKit builds from a Git repository or a host directory, with a live log, cancel and rebuild |
| **Pipelines** | A YAML file that builds several images under one version tag and deploys them, with live progress; deploy an earlier version again with one click |
| **Environments** | Named, ordered stages (dev, staging, prod) shared by both runtimes; placement rules; protected environments |
| **Secrets, variables & credentials** | Encrypted, versioned secrets (`${{ secrets.NAME }}`) and plain variables (`${{ vars.NAME }}`) in shared groups, scoped by cluster, namespace or environment; one credential library (SSH keys, passwords, tokens) per workspace |
| **Teams** | Workspaces, members and roles; custom roles with fine-grained permissions; audit log |
| **Observe** | Overview of servers, clusters and applications; background health checks; run history |
| **AI agents** | Built-in MCP server with personal access tokens (read-only tools today) |
| **Database** | SQLite out of the box, PostgreSQL by configuration |

## How it compares

TimeOps sits between the single-host PaaS tools and the Kubernetes delivery tools. The table shows what each tool
does **out of the box**, as its own documentation describes it: ✅ built in, ◐ partial, plugin or paid tier,
❌ not available or not documented, 🛣️ on the TimeOps roadmap.

| | **TimeOps** | Coolify | Dokploy | CapRover | Dokku | Kamal | Kubero | Argo CD |
|---|---|---|---|---|---|---|---|---|
| **Provisioning** | | | | | | | | |
| Prepare a bare server over SSH (installs Docker) | ✅ | ✅ | ✅ | ◐ ¹ | ❌ ² | ✅ | ❌ | ❌ |
| Install k3s on a server | ✅ | ❌ | ❌ | ❌ | ✅ | ❌ | ❌ | ❌ |
| Host hardening (firewall, SSH) as repeatable steps | ◐ ¹⁹ | ❌ ³ | ◐ ⁴ | ❌ | ◐ ⁵ | ❌ | ❌ | ❌ |
| Runs outside what it manages, no agent | ✅ | ◐ ⁶ | ◐ ⁷ | ❌ ⁸ | ❌ ⁸ | ✅ | ❌ ⁹ | ◐ ⁹ |
| **Docker** | | | | | | | | |
| Web UI | ✅ | ✅ | ✅ | ✅ | ◐ paid | ❌ | ✅ | ✅ |
| Docker Compose apps | ✅ | ✅ | ✅ | ◐ subset | ❌ | ❌ | ❌ | ❌ |
| One-click templates | ✅ 43 | ✅ 360+ | ✅ 700+ | ✅ 300+ | ❌ | ❌ | ✅ 160+ | ❌ |
| Automatic HTTPS (Let's Encrypt) | ✅ | ✅ | ✅ | ✅ | ◐ plugin | ◐ one server | ✅ | ❌ |
| Build images from Git | ◐ ¹⁰ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ❌ |
| Auto-deploy on push | 🛣️ | ✅ | ✅ | ✅ | ◐ | ❌ | ✅ | ✅ |
| Preview deployments per pull request | 🛣️ | ✅ | ✅ | ❌ | ❌ | ❌ | ✅ | ✅ |
| **Kubernetes** | | | | | | | | |
| Deploy to Kubernetes | ✅ | ❌ | ❌ | ❌ | ✅ | ❌ | ✅ | ✅ |
| Any Helm chart (repository, OCI) | ✅ | ❌ | ❌ | ❌ | ◐ ¹¹ | ❌ | ◐ ¹¹ | ✅ |
| Plain YAML manifests | ✅ | ❌ | ❌ | ❌ | ◐ ¹² | ❌ | ❌ | ✅ |
| Diff before apply | ✅ | ❌ | ❌ | ❌ | ✅ | ❌ | ❌ | ✅ |
| Live resource tree, health, pod logs | ✅ | ❌ | ❌ | ❌ | ◐ | ❌ | ◐ logs | ✅ |
| Continuous Git sync (GitOps) | 🛣️ | ❌ | ❌ | ❌ | ❌ | ❌ | ◐ | ✅ |
| **Kubernetes cluster management** | | | | | | | | |
| Create a cluster from a bare server | ✅ | ❌ | ❌ | ❌ | ✅ | ❌ | ❌ ¹³ | ❌ |
| Connect existing clusters (kubeconfig) | ✅ | ❌ | ❌ | ❌ | ❌ | ❌ | ✅ | ✅ |
| Several clusters from one place | ✅ | ❌ | ❌ | ❌ | ❌ | ❌ | ◐ | ✅ |
| Multi-node | ◐ ¹⁴ | ◐ | ✅ Swarm | ✅ Swarm | ✅ k3s | ✅ | ✅ | ✅ |
| **Platform** | | | | | | | | |
| Environments (dev / staging / prod) | ✅ | ✅ | ✅ | ◐ projects | ❌ | ✅ | ✅ | ◐ projects |
| Encrypted secrets with references | ✅ | ✅ | ✅ | ❌ | ❌ | ◐ ¹⁵ | ❌ | ❌ ¹⁶ |
| Custom roles and permissions | ✅ | ◐ ¹⁷ | ◐ paid | ❌ | ◐ paid | ❌ | ❌ | ✅ |
| Audit log | ✅ | ✅ | ◐ paid | ❌ | ◐ paid | ◐ | ◐ | ◐ |
| Browser terminal | ✅ | ✅ | ✅ | ❌ | ❌ | ❌ | ✅ | ◐ off by default |
| Notifications and alerts | 🛣️ | ✅ | ✅ | ◐ paid | ◐ plugins | ◐ hooks | ✅ | ✅ |
| Database / volume backups built in | ❌ ¹⁸ | ✅ | ✅ | ◐ config only | ✅ | ❌ | ❌ | ❌ |
| Built-in MCP server | ◐ read-only | ✅ | ◐ separate package | ❌ | ❌ | ❌ | ❌ | ❌ |
| License | Apache-2.0 | Apache-2.0 | Apache-2.0 + source-available `/proprietary` | Apache-2.0 | MIT (Pro: commercial) | MIT | GPL-3.0 | Apache-2.0 |

1. The manual setup has you install Docker yourself; the one-line installer targets a fresh Ubuntu server.
2. Dokku is installed on the server itself (bootstrap script), not prepared from outside.
3. Firewall and SSH hardening are documented as manual steps.
4. Fail2ban and SSH settings from the UI; the firewall is only reported.
5. Community UFW plugin.
6. Its monitoring container (Sentinel) runs on each server, on by default for new servers.
7. Servers are managed over SSH; the docs do not say whether self-hosted monitoring adds an agent.
8. Installed on the server it runs apps on; more nodes join a Docker Swarm (CapRover) or a k3s cluster (Dokku).
9. Runs inside a Kubernetes cluster. Argo CD reaches further clusters through a service account.
10. BuildKit builds from a repository or a host directory; pushing to a registry is on the roadmap.
11. Helm is used internally (Dokku's per-app releases, Kubero's add-ons); no arbitrary user charts documented.
12. Kustomize post-processing of the generated output.
13. Creates clusters through cloud provider APIs (GKE, DigitalOcean, Linode, Scaleway) or Kind, not on a bare server.
14. Any multi-node cluster you connect; multi-node k3s from a bare server is on the roadmap.
15. Secrets fetched from external password managers; the local secrets file is plain dotenv.
16. The docs recommend external tools (Sealed Secrets, External Secrets Operator).
17. Fixed roles (Owner, Admin, Member) with per-resource access levels.
18. On purpose: data backups are left to dedicated tools (Velero, the database operator's own backups), with tested
    walkthroughs: [PostgreSQL with CloudNativePG](docs/user-guide/walkthroughs/postgres-cnpg-backup.md).
19. Firewall only (the `base` profile); SSH hardening is on the roadmap.

**Argo CD** is not a PaaS: it is a GitOps delivery tool for Kubernetes and works well next to TimeOps. TimeOps covers
the steps before it (the server, the cluster) and the Docker side it does not cover.

Values come from each project's own website, README and documentation, checked in December 2026. Template counts are
the projects' own figures. Spotted a mistake? Open an issue and we will fix it.

## Install

Pick the newest version on the [Releases](https://github.com/time-forge/TimeOps/releases) page (a tag like `v0.1.0-dev.N`) and put
it in place of `<version>`. On a Linux server (installs Docker when missing, keeps the master key in
`/etc/timeops/master.env`):

```bash
curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/install.sh -o install.sh
sudo sh install.sh --version <version>
```

Open `http://<server>:8080`: the first visit creates the first admin. Run the script again with a newer
version to upgrade (the database is backed up first). Step by step:
[install](docs/user-guide/server/install.md), [update](docs/user-guide/server/update.md).

Or with Docker directly:

```bash
openssl rand -base64 32 > timeops-master.key     # once: the master key, keep a copy apart from the data
docker run -d --name timeops -p 8080:8080 -v timeops-data:/data \
  -e Encryption__MasterKey="$(cat timeops-master.key)" ghcr.io/time-forge/timeops:<version>
```

Image tags have no `v` (`0.1.0-dev.N`); all of them are on the
[image page](https://github.com/time-forge/TimeOps/pkgs/container/timeops). Always use a fixed version: development
versions get no `latest` tag.
Kubernetes install, the master key, upgrades: [docs/releases.md](docs/releases.md). Backups of TimeOps itself:
[docs/user-guide/backup.md](docs/user-guide/backup.md).

## Documentation

- [User guide](docs/user-guide/README.md): how to use TimeOps, with walkthroughs (PostgreSQL, MongoDB,
  Cloudflare Tunnel, backups to S3).
- [Roadmap](docs/roadmap.md): what is built and what comes next.
- [Security](docs/security.md) and [SECURITY.md](SECURITY.md): the security plan and how to report a vulnerability.

## Develop

Requirements: .NET SDK 10.0.405 (`backend/global.json`), Node 22.13+ with pnpm 10, `openssl`, `helm` and `git` on the
`PATH` (application renders and Git sources).

### Backend (once per machine: your settings)

The Api needs its settings and a **master key**; it stops at start without them. Git ignores `appsettings.json` and
`appsettings.Development.json`; the one committed template is `appsettings.Sample.json`:

```bash
cd backend/Src/TimeOps.Api
cp appsettings.Sample.json appsettings.json
openssl rand -base64 32        # paste the output as Encryption:MasterKey in appsettings.json
```

- `appsettings.json` stays on your machine (ignored by Git and by the Docker build). Optional overrides for
  development only go in `appsettings.Development.json` (ignored too).
- Keep the key: the development database (`timeops.db`) only opens with the key it was created with. Lost it?
  Delete `timeops.db*` and start over with a new key.
- The sample also holds the database settings (SQLite by default, PostgreSQL as an option) and `Mcp:Enabled`.
- When the sample gains a setting, copy it into your `appsettings.json`.

Then:

```bash
cd backend
dotnet run --project Src/TimeOps.Api            # http://localhost:5000, migrates the database on start
```

### Frontend

```bash
cd frontend
pnpm install && pnpm dev       # Vite proxies /api and /hubs to the Api above
```

Sign in through the UI (the first visit creates the first admin). Checks: `pnpm lint && pnpm typecheck && pnpm test`.

### Tests

```bash
cd backend
dotnet test --solution TimeOps.slnx                                       # SQLite
TIMEOPS_TEST_DB_PROVIDER=postgres dotnet test --solution TimeOps.slnx     # the same tests on PostgreSQL
```

Tests run with their own fixed master key and their own database; they do not need your local settings.

Code coverage: an HTML report in `backend/coverage-report/index.html` (EF migrations and test projects are not counted):

```bash
cd backend
dotnet tool restore && rm -rf TestResults
dotnet test --solution TimeOps.slnx -- --coverage --coverage-output-format cobertura --coverage-settings "$PWD/coverage.settings.xml"
dotnet reportgenerator -reports:"TestResults/*.cobertura.xml" -targetdir:coverage-report -reporttypes:"Html;TextSummary"
```

### Claude Code (optional)

The repository's `.claude/` holds rules, skills and settings for Claude Code; `.claude/settings.json` turns on the
`superpowers` plugin, which still has to be installed once per clone:

```bash
claude plugin install superpowers@claude-plugins-official --scope project
```

Without it Claude Code still works, following `AGENTS.md` and `.claude/` alone.

## License

[Apache License 2.0](LICENSE). No proprietary or source-available parts.
