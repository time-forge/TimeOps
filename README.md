# TimeOps

[![Release](https://github.com/time-forge/TimeOps/actions/workflows/release.yml/badge.svg?event=release)](https://github.com/time-forge/TimeOps/actions/workflows/release.yml)
![Line coverage](https://github.com/time-forge/TimeOps/raw/badges/badge_linecoverage.svg)
![Branch coverage](https://github.com/time-forge/TimeOps/raw/badges/badge_branchcoverage.svg)

A self-hosted build, deploy and provisioning platform: provision servers over SSH (k3s, firewall, SSH hardening),
manage clusters and deploy applications (Helm charts, OCI charts, plain YAML, Git) with plan / apply, workspace
secrets and environments. ASP.NET Core (.NET 10) API with a React UI, shipped as one container image and as a desktop
app for macOS and Linux.

## Run it

```bash
openssl rand -base64 32 > timeops-master.key     # once: the master key, keep a copy apart from the data
docker run -d --name timeops -p 8080:8080 -v timeops-data:/data \
  -e Encryption__MasterKey="$(cat timeops-master.key)" ghcr.io/time-forge/timeops:<version>
```

`<version>`: the newest release, from [Releases](https://github.com/time-forge/TimeOps/releases) or
[Docker Hub](https://hub.docker.com/r/ghcr.io/time-forge/timeops/tags) (a tag like `X.Y.Z` or `X.Y.Z-dev.N`). Always a fixed version, never
`latest`: pre-releases get no `latest` tag, and a fixed tag decides when you upgrade.

Open `http://localhost:8080`: the first visit creates the first admin. Kubernetes, the master key, upgrades and
releases: [docs/releases.md](docs/releases.md). Backups: [docs/user-guide/backup.md](docs/user-guide/backup.md).

### Desktop app (macOS, Linux x64)

```bash
curl -fsSL https://github.com/time-forge/TimeOps/releases/latest/download/install.sh | sh
```

Or download the `.dmg`, `.AppImage` or `.deb` from [Releases](https://github.com/time-forge/TimeOps/releases):
[install guide](docs/user-guide/desktop/install.md) (macOS asks once to *Open Anyway*: the build is not signed with an
Apple Developer ID yet).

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

### Desktop app

Requires Rust (rustup) besides the above. Build the bundled Api and helm, then the app:

```bash
sh deploy/desktop/build-sidecar.sh aarch64-apple-darwin     # or x86_64-apple-darwin, x86_64-unknown-linux-gnu
pnpm -C desktop install && pnpm -C desktop tauri build --bundles app
```

Requirements per OS, running it, starting from scratch and the shell's tests: [deploy/desktop/README.md](deploy/desktop/README.md).

### Claude Code (optional)

The repository's `.claude/` holds rules, skills and settings for Claude Code; `.claude/settings.json` turns on the
`superpowers` plugin, which still has to be installed once per clone:

```bash
claude plugin install superpowers@claude-plugins-official --scope project
```

Without it Claude Code still works, following `AGENTS.md` and `.claude/` alone.

## Documentation

- [docs/user-guide/](docs/user-guide/README.md): how to use TimeOps, with walkthroughs (PostgreSQL, MongoDB,
  Cloudflare Tunnel, ObjectStore, backups).
- [docs/roadmap.md](docs/roadmap.md): the plan; [AGENTS.md](AGENTS.md): conventions and decisions for contributors
  and coding agents.
- [docs/releases.md](docs/releases.md): the image, Kubernetes, the master key, upgrades and the release workflow.
