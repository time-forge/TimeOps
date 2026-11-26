# TimeOps

A self-hosted build, deploy and provisioning platform: provision servers over SSH (k3s, firewall, SSH hardening),
manage clusters and deploy applications (Helm charts, OCI charts, plain YAML, Git) with plan / apply, workspace
secrets and environments. ASP.NET Core (.NET 10) API with a React UI, shipped as one container image.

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

## Develop

Requirements: .NET SDK 10.0.403 (`backend/global.json`), Node 22.13+ with pnpm 10, `openssl`, `helm` and `git` on the
`PATH` (application renders and Git sources).

### Backend (once per machine: your settings)

The Api needs a **master key** and stops at start without one. Personal settings go in
`backend/Src/TimeOps.Api/appsettings.Development.local.json`, which Git ignores; a commented template is next to it:

```bash
cd backend/Src/TimeOps.Api
cp appsettings.Development.local.json.example appsettings.Development.local.json
openssl rand -base64 32        # paste the output as Encryption:MasterKey in appsettings.Development.local.json
```

```json
{
  "Encryption": { "MasterKey": "<the 44 characters from openssl>" }
}
```

- Never put the key in `appsettings.json` or `appsettings.Development.json`: they are committed, and
  `appsettings.json` goes into the image.
- Keep the file: the development database (`timeops.db`) only opens with the key it was created with. Lost it?
  Delete `timeops.db*` and start over with a new key.
- The template also shows the database settings (SQLite by default, PostgreSQL as an option).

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

Sign in through the UI (the first visit creates the first admin). Lint and types: `pnpm lint && pnpm typecheck`.

### Tests

```bash
cd backend
dotnet test --solution TimeOps.slnx                                       # SQLite
TIMEOPS_TEST_DB_PROVIDER=postgres dotnet test --solution TimeOps.slnx     # the same tests on PostgreSQL
```

Tests run with their own fixed master key and their own database; they do not need your local settings.

## Documentation

- [docs/user-guide/](docs/user-guide/README.md): how to use TimeOps, with walkthroughs (PostgreSQL, MongoDB,
  Cloudflare Tunnel, ObjectStore, backups).
- [docs/roadmap.md](docs/roadmap.md): the plan; [AGENTS.md](AGENTS.md): conventions and decisions for contributors
  and coding agents.
- [docs/releases.md](docs/releases.md): the image, Kubernetes, the master key, upgrades and the release workflow.
