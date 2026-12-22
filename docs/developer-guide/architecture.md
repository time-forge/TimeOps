# Architecture

TimeOps is one ASP.NET Core application that serves the API and the React UI from one container image. A command-line
host (`timeops`) over the same layers comes later, which is why the logic knows nothing about HTTP.

## Projects

Under `backend/`:

| Project | Holds |
|---|---|
| `Core/TimeOps.EfCore.Extensions` | `IRepository<T>`, base entities, EF Core helpers |
| `Core/TimeOps.Caching` | `ICacheService`: in memory, or memory + Redis |
| `Core/TimeOps.Security`, `Core/TimeOps.Security.AspNetCore` | Security rules (matching, validation) and their middleware |
| `Src/TimeOps.Provisioning` | Engine: YAML profiles, steps, SSH |
| `Src/TimeOps.Kubernetes` | Engine: Helm rendering, manifests, server-side apply, health |
| `Src/TimeOps.Sources` | Engine: Git fetch, cache, snapshots |
| `Src/TimeOps.Docker` | Engine: `docker compose` over SSH |
| `Src/TimeOps.Builds` | Engine: image builds with BuildKit |
| `Src/TimeOps.Domains` | Entities and repository interfaces |
| `Src/TimeOps.Contracts` | Request and response records |
| `Src/TimeOps.Application` | Service interfaces, validators, error catalogs, interfaces for external systems |
| `Src/TimeOps.Infra` | Service and repository implementations, `AppDbContext`, adapters |
| `Src/TimeOps.Migrations.Sqlite`, `Src/TimeOps.Migrations.Postgres` | EF Core migrations, one project per database |
| `Src/TimeOps.Mcp` | MCP server for AI agents, hosted by the Api on `/mcp` |
| `Src/TimeOps.Api` | Host: endpoints, SignalR hubs, background workers, the embedded UI |
| `Src/TimeOps.Cli` | Host: the command line (later) |
| `Tests/` | See [Testing](testing.md) |

The UI is in `frontend/`, the Dockerfile and install scripts in `deploy/`.

## A request, from the browser to the database

```
React page → endpoint (Api) → service (interface in Application, code in Infra) → repository (Infra) → database
                                                                                → engine or adapter → server, cluster, Git
```

- **Endpoint** (`TimeOps.Api/Endpoints`): reads the request, calls one service method, turns the result into a response.
  Nothing else.
- **Service** (`TimeOps.Infra/Services/{Feature}`): the use case. Validates, applies the rules, calls repositories and
  engines, saves once.
- **Repository** (`TimeOps.Infra/Repos`): answers named questions about one kind of entity, always within a workspace.
- **Engine**: does the work on a server or a cluster. It has no database and does not know who asked.

Long work (provisioning, builds, deploys) does not happen in the request: the service saves a **run** and a background
worker executes it. See [Runs](conventions.md#runs-and-background-work).

## What may depend on what

An arrow points from a project to the one that uses it:

```
Provisioning, Kubernetes, Sources, Docker, Builds ──▶ Application
Core/EfCore.Extensions ──▶ Domains
Core/Security, Core/Caching ──▶ Application
Domains, Contracts ──▶ Application ──▶ Infra ──▶ Migrations.* ──▶ Api, Cli
Application, Contracts ──▶ Mcp ──▶ Api
```

- **Engines** use no other TimeOps project, no EF Core and no ASP.NET. They can be tested and reused alone.
- **`Core/` libraries** use no TimeOps project outside `Core/`.
- **`Domains`** never uses ASP.NET, `Application`, `Contracts` or `Infra`.
- **`Application` and `Infra`** never use ASP.NET. Everything about HTTP lives in `TimeOps.Api`.
- **`Mcp`** calls the services like the endpoints do and never uses `Infra`.
- Add a NuGet package only when code needs it; versions live in `backend/Directory.Packages.props`. Each project's
  `packages.lock.json` records every package with its hash: a restore or build updates it when packages change, so
  commit it with the change. CI and the image build restore in locked mode and fail when it is out of date (run
  `dotnet restore` and commit) or when a package's hash differs.

`TimeOps.slnx` lists the projects: keep it in step with the folders.

## Decisions worth knowing

- **No agent on servers.** TimeOps reaches servers over SSH and clusters through their API; a server never calls back.
- **A workspace is the tenant.** Every business table has a `workspace_id` and every query filters by it.
- **SQLite by default, PostgreSQL as an option.** Every model and query works on both.
- **The database decides who does what**, never the memory of a process, so a restart or a second process is safe.
- **Secrets are encrypted** with keys protected by the installation's master key, which is never in the database.
- **The proxy on Docker hosts reads files only**: it never gets the Docker socket, and your compose file is not rewritten.

Next: [Conventions](conventions.md).
