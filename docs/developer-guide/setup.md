# Setup

## Requirements

- .NET SDK 10.0.405 (pinned in `backend/global.json`)
- Node 22.13+ with pnpm 10
- `openssl`, `helm` and `git` on the `PATH` (`helm` and `git` for application renders and Git sources)

Commands below start from the root of the repository.

## Backend

Once per machine, create your settings. The Api needs a **master key** and stops at start without one. Git ignores
`appsettings.json` and `appsettings.Development.json`; the one committed template is `appsettings.Sample.json`:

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

Then run it:

```bash
cd backend
dotnet run --project Src/TimeOps.Api            # http://localhost:5000, migrates the database on start
```

## Frontend

The Api must be running: the UI has no mock data.

```bash
cd frontend
pnpm install && pnpm dev       # http://localhost:5173; Vite proxies /api and /hubs to the Api above
```

Sign in through the UI (the first visit creates the first admin).

After a change to the Api's requests or responses, generate the TypeScript types again while the Api runs:

```bash
cd frontend
pnpm gen:api                   # writes src/@types/api.gen.ts
```

## Container image

```bash
docker build -f deploy/docker/Dockerfile -t timeops .
```

## Coding agents (optional)

Coding agents read their own instructions: `AGENTS.md` and `.claude/`. You do not need them to contribute; this guide
is the version for people. For Claude Code, `.claude/settings.json` turns on the `superpowers` plugin, which still has to
be installed once per clone:

```bash
claude plugin install superpowers@claude-plugins-official --scope project
```

Without it Claude Code still works.

Next: [Architecture](architecture.md).
