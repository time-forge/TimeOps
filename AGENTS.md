# AGENTS.md

Instructions for coding agents working in this repository. Keep this file under 300 lines; topic-specific
rules live in `.claude/rules/`. The plan is in `docs/roadmap.md`.

**Use English for all repository content** (code, comments, identifiers, docs, commit messages). Conversations
with the user may be in any language.

**Keep the impact on existing code as small as possible.** If a change touches existing code, or you are not sure
whether it does, ask the user before going on.

## What this is

TimeOps is a **self-hosted build, deploy & provisioning platform** (C# / .NET 10, React later). It ships as two
hosts over the same backend layers:

- **TimeOps platform** (phase 1, current): ASP.NET Core API + React UI, later packaged as a desktop app.
  Provisions servers over SSH (agentless configuration management: k3s, firewall, SSH hardening);
  later GitHub → BuildKit build → registry push → deploy to Docker or k3s/k8s.
- **`timeops` CLI** (later): the same provisioning from a terminal. Runs locally, SQLite only.

## Repository layout

```
backend/                          .NET solution (TimeOps.slnx, global.json, Directory.*.props)
  Core/TimeOps.EfCore.Extensions  IRepository<T>/Repository<T>, Entity, AuditedEntity, EF helpers
  Core/TimeOps.Security           security rules library (matching, validation, snapshot); no TimeOps project, no DB, no ASP.NET
  Core/TimeOps.Security.AspNetCore  its middleware: rate limit counting, rule refresh; TimeOps.Security + ASP.NET only
  Src/TimeOps.Provisioning        configuration-management engine (YAML profiles, step engine, SSH); no DB
  Src/TimeOps.Kubernetes          deploy engine (helm template, manifests, server-side apply, health, chart repositories); no DB
  Src/TimeOps.Sources             source engine (git fetch, per-tenant cache, guarded snapshots); no DB
  Src/TimeOps.Docker              Docker engine (docker compose over SSH via IDockerShell, fixed scripts); no DB
  Src/TimeOps.Builds              build engine (BuildKit via docker buildx over IBuildShell, context on stdin); no DB
  Src/TimeOps.Domains             entities (AggregateRoot) + repository interfaces (Repositories/)
  Src/TimeOps.Contracts           request/response records + command/query messages; no dependencies
  Src/TimeOps.Application         contracts of the logic: service interfaces, validators, errors, mappings, ports
  Src/TimeOps.Infra               service implementations, repositories, AppDbContext, EF configurations, adapters, DI
  Src/TimeOps.Migrations.Sqlite   EF migrations for SQLite only
  Src/TimeOps.Migrations.Postgres EF migrations for Postgres only
  Src/TimeOps.Cli                 host: `timeops` binary
  Src/TimeOps.Mcp                 MCP server for AI agents (tools, access-token auth); hosted by Api on /mcp, no Infra
  Src/TimeOps.Api                 host: minimal API, SignalR, workers (phase 2)
  Tests/                          integration tests, provisioning E2E
frontend/                         React UI (Vite, TS, TanStack, shadcn on Base UI); see .claude/rules/frontend.md
desktop/                          desktop app (Tauri v2 shell, Rust): Api as sidecar; see .claude/rules/desktop.md
deploy/desktop/                   build-sidecar.sh (Api + helm for the bundle), install.sh (one-line installer)
deploy/docker/                    Dockerfile (the platform image: Api + embedded UI, helm, git, sqlite3), install.sh / uninstall.sh (server install)
deploy/k8s/timeops.yaml           install on Kubernetes with kubectl (one pod, SQLite volume); Helm chart later
docs/                             roadmap.md, releases.md (image, tags, release workflow), application-delivery.md, ui.md, database.md (ERD; update with every schema change), provisioning.md, proxy.md (domains: TimeOps ↔ Traefik), security.md (security plan: `SEC-xx` items with status), outbox.md (background work after a change), docker-route-sync.md
  user-guide/                     end-user docs (how to use the UI); update when a user-facing flow changes
```

`TimeOps.slnx` uses the `.slnx` format: keep `<Folder>`/`<Project>` entries in sync with the directories.

## Dependency rules

```
Provisioning, Kubernetes, Sources, Docker, Builds ◀── Application
Core/EfCore.Extensions ◀── Domains
Core/Security ◀── Core/Security.AspNetCore
Core/Security ◀── Application, Core/Security.AspNetCore ◀── Api
Domains, Contracts ◀── Application ◀── Infra ◀── Migrations.* ◀── Cli, Api
Contracts ◀── Cli, Api
Application, Contracts ◀── Mcp ◀── Api
```

- Dependencies point downward only. Hosts (`Cli`, `Api`) are thin: they parse input, call services, render output.
- **`TimeOps.Domains` references only `Core/TimeOps.EfCore.Extensions` and `Microsoft.Extensions.Identity.Stores`**
  (EF Core through it is accepted; Identity.Stores holds `IdentityUser`/`IdentityRole` and is not ASP.NET): never
  ASP.NET, Application, Contracts or Infra.
- **`TimeOps.Provisioning` references no other TimeOps project and no EF, ASP.NET or Wolverine.** Allowed:
  SSH.NET, YamlDotNet, `Microsoft.Extensions.*.Abstractions` (BouncyCastle only via SSH.NET). See
  `.claude/rules/provisioning.md`.
- **`TimeOps.Kubernetes` references no other TimeOps project (not even Provisioning) and no EF or ASP.NET.** Allowed:
  KubernetesClient, CliWrap, YamlDotNet, `Microsoft.Extensions.*.Abstractions`. See `.claude/rules/kubernetes.md`.
- **`TimeOps.Sources` references no other TimeOps project and no EF or ASP.NET.** Allowed: CliWrap,
  `Microsoft.Extensions.*.Abstractions`. git CLI only (no LibGit2Sharp); Linux and macOS only. See `.claude/rules/sources.md`.
- **`Core/TimeOps.Security` references no other TimeOps project, no NuGet package and no ASP.NET**, and stays AOT
  compatible: it is written to be reused by other applications. See `.claude/rules/security.md`.
- **`TimeOps.Docker` and `TimeOps.Builds` reference no other TimeOps project and no NuGet package**; they reach a host
  only through `IDockerShell` / `IBuildShell` (Infra: SSH.NET, pinned key). See `.claude/rules/docker.md`, `builds.md`.
- **`Application` and `Infra` must not reference ASP.NET** (`Microsoft.AspNetCore.App`), because the CLI is a host
  too. HTTP concerns (envelope, exception handler, ProblemDetails) live only in `TimeOps.Api`.
- The CLI references `Migrations.Sqlite` only; the Api references both migration projects.
- **`TimeOps.Mcp` references only Application and Contracts (+ ASP.NET, `ModelContextProtocol.AspNetCore`), never
  Infra or the Api.** Tools call `IXxxService` like endpoints do; a host calls `AddTimeOpsMcp` + `MapTimeOpsMcp`, so it
  can move to a host of its own later. Guide: `docs/mcp.md`.
- NuGet packages are added only when code needs them; versions live in `backend/Directory.Packages.props`.

## Layering and patterns

- **Use cases are services** (no mediator library): interface `IXxxService` in
  `TimeOps.Application/Features/{Feature}/`, implementation `public sealed class XxxService` in
  `TimeOps.Infra/Services/{Feature}/`. One method per use case, split by area (`IServerService`,
  `IServerConnectionService`, ...) so no service grows into a god class. Registered by convention (sealed
  `*Service`/`*Repository` → matching interface, Scrutor). **Services never inject `AppDbContext`**: data goes
  through the Domain repositories.
  - Methods return `Result` / `Result<T>` (FluentResults). Failures are `AppError` entries of the feature's catalog
    (`return WorkspaceErrors.LastWorkspace;`), codes as constants in `XxxErrors.Codes`. Standard:
    `.claude/rules/backend.md` "Errors".
  - Every command method calls `IValidator<TRequest>.ValidateAsync(...)` itself as its first step.
- **Api** (web + desktop sidecar): minimal API endpoints implement `IEndpoint`, are mapped under `/api/v1`, inject the
  service and map results with `ApiResults.FromResult(...)`. Never touch `DbContext` or repositories from an endpoint.
- **CLI** (later): resolves the same services from DI.
- **Repositories**: one per aggregate root (`IServerRepository : IRepository<Server>`), interface in
  `TimeOps.Domains/Repositories/`, implementation in `TimeOps.Infra/Repos/`; every method takes `workspaceId` (installation-level ones, `IUserRepository` / `IApiTokenRepository` / `ITwoFactorRepository`, a user id, `IRoleRepository` a role id, `ISecurityRuleRepository` a rule id; `IWorkspaceMemberRepository` a user id and workspace ids);
  returns entities or primitives, never Contracts DTOs (the Domain does not reference Contracts).
- **Secrets**: always through `ISecretProtector` (Encrypt/Decrypt, versioned ciphertext); nothing else touches
  Data Protection.
- Detailed per-layer conventions: `.claude/rules/backend.md`.
- **Ports for external systems** (platform): `IGitSourceProvider`, `IImageBuilder`, `IDeploymentTarget`,
  `IProxyProvider`, `IBuildQueue` in `TimeOps.Application/Abstractions/`; adapters in
  `TimeOps.Infra/{Git,Build,Deploy,Proxy}/`, registered by hand by `Platform:Mode = docker | kubernetes`.
- **Options**: `AddOptions<T>().Bind(...).Validate(...).ValidateOnStart()`. Bad config must fail at startup.
- **Runtime settings only through `ISettingsService`** (2026-12-05; appsettings / defaults now, database later; host
  config excluded). Settings stored in the database go in the **one `settings` table** (2026-12-08: a JSON section per
  row, installation-wide or per workspace), never a table per feature: `.claude/rules/backend.md` "Settings". Exception:
  `security_rules` (many ordered rows, each with a switch and an audit trail).

## Domain conventions

- Entities derive from `AggregateRoot`: private setters, a validating constructor, a private parameterless
  constructor for EF, explicit `Update(...)` methods. Exception: `User`/`Role` derive from Identity's
  `IdentityUser<Guid>`/`IdentityRole<Guid>` (single inheritance); they are installation-level (no workspace) and
  accessed through `UserManager`/`RoleManager` (+ `IUserRepository` for queries they lack).
- IDs: `Guid.CreateVersion7()`. Timestamps: UTC `DateTime` (`...At`).
- **No magic strings**: literals only in constant declarations (or the catalog that owns them); everything else
  references the constant. Domain constants are `public const string` next to their type.
- One `IEntityTypeConfiguration<T>` per entity under `TimeOps.Infra/Configurations/`.
  `OnModelCreating` stays `ApplyConfigurationsFromAssembly(...)`. Table names are snake_case.
- Response contracts use the same CLR types as the entity (`Guid`, `DateTime`), not pre-converted strings.

## Decisions (agreed)

| Topic             | Decision                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           | Why                                                                                                                                                                       |
| ----------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| .NET              | **.NET 10 LTS**, SDK 10.0.405 pinned in `backend/global.json`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      | LTS until Nov 2028; .NET 11 (STS) adds no support time                                                                                                                    |
| Hosts             | Api (+ React, + desktop shell) and CLI over the same Application/Infra                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                             | One codebase, several products                                                                                                                                            |
| Engine            | Separate project `TimeOps.Provisioning`, no DB                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     | Compiler-enforced boundary; reusable by any host                                                                                                                          |
| Deploy            | Separate project `TimeOps.Kubernetes` (no DB): `helm template` (CLI) + server-side apply; managed installs are **Applications** (C# `App`), "Release" is reserved for versions                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     | Same boundary as provisioning; CLI reuses it without the Api                                                                                                              |
| Database          | **SQLite first** for every host. CLI and desktop: SQLite only; Api: `Database:Provider = sqlite \| postgres` (default sqlite)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      | Local tools need zero setup; a shared platform may need Postgres                                                                                                          |
| Date/time         | **UTC `DateTime` everywhere**, no `DateTimeOffset`                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 | Both providers compare and sort it natively                                                                                                                               |
| Use cases         | **Services**: interface in Application, implementation in Infra, injected into minimal API endpoints; no mediator library (Wolverine was tried and dropped)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        | No codegen step or runtime compiler; Api, CLI and workers call the same services                                                                                          |
| Profiles          | **YAML**, strict parsing, steps `check` → `run`/`upload` → re-check                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                | Familiar to configuration-management users; data, not C#                                                                                                                  |
| Desired state     | `cluster.yaml` + `timeops cluster apply`; DB = observed state + history                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            | Declarative desired-state model                                                                                                                                           |
| SSH keys          | CLI stores only the key **path**; platform encrypts keys (`ISecretProtector`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      | No secret next to its own key ring                                                                                                                                        |
| Workspace secrets | `workspace_secrets` (encrypted, versioned) in **secret groups** (name unique per group; default group id = workspace id; `provider` = `timeops`, external stores later); applications attach groups in order, `${{ secrets.NAME }}` (UPPER_SNAKE_CASE) resolves from the last group holding it (`SecretResolution`, the one resolver); the UI picks **one group on top of `default`** (`[default, picked]`; other layouts keep the ordered list); group scopes (cluster + namespace pattern) checked on save and at run; resolved per run, never stored in sources or runs; store values replace cluster values, checksum rollout, "save and apply" one app per cluster at a time                                                                                                                                                                                                                  | Charts and YAML stay free of passwords; one chart for every environment (variable-group style); ESO / Key Vault later                                                     |
| Environments      | Workspace = project; **one `environments` table for every runtime** (C# `AppEnvironment`) named freely, ordered, `protected`; Kubernetes and Docker applications pick one (`applications.environment_id` / `docker_applications.environment_id`, single-column FK `SET NULL`); placement rules (`target` cluster + namespace pattern, or Docker host; `default` / `only`) checked on save; secret group scopes may name an environment. Promotion copies a version, never configuration (later)                                                                                                                                                                                                                                                                                                                                                                                                    | One chart per stage without a project layer; protect prod; keep secrets per stage                                                                                         |
| Credentials       | One **library** per workspace in `credentials` (credential kinds `username_password`, `ssh_key`, `token`; `ISecretProtector` purpose `credential`); consumers store only a `credential_id` and accept kinds (`CredentialConsumers`: servers ssh_key/username_password, Git token/username_password); unnamed = private to one server; delete in use → 409; separate from workspace secrets                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         | Pick a login by name everywhere (servers, Git, later registries/webhooks); rotate in one place                                                                            |
| Kubeconfigs       | Stored encrypted for every cluster (`ISecretProtector`, purpose `kubeconfig`), never returned or logged. Server clusters: `k3s.yaml` read over SSH once (create, backfill, "Refresh credentials"), then the API is called **directly** at `https://<node>:6443` like imported clusters; the SSH tunnel connector stays for later reuse                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                             | One connection path for every cluster; polling the API must not open SSH per request                                                                                      |
| Master key        | Data Protection's key ring stays in the DB, **each key encrypted with a master key from config** (`Encryption:MasterKey`, 32 bytes Base64, AES-256-GCM, `IMasterKeySource`; on Kubernetes the env var from a Secret `secretKeyRef`; the Api removes `Encryption__*` from its environment once read, so helm/git never inherit it; never in a committed appsettings file); required on every Api, Development included (developers: their git-ignored `appsettings.json`, copied from `appsettings.Sample.json`, the only committed settings file); desktop: generated by the shell on the first run, kept in the OS credential store (macOS Keychain, Linux Secret Service), passed as `Encryption__MasterKey`, never regenerated over an existing database; CLI decides with its packaging; plain keys of older databases are encrypted on start; a wrong key stops the start. Secrets keep `dp1` | A database or backup alone decrypts nothing (same model as ObjectStore); no ciphertext rewrite                                                                              |
| Agentless         | **No TimeOps agent on servers** (no monitoring agent container on each server): provisioning, Docker deploys and server state go over SSH, clusters through their API; TimeOps always pulls, a server never calls back. Workloads the user installs (exporters, Prometheus) are applications, not agents                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           | Agentless model; the desktop app sits behind NAT where a server cannot reach it; no extra root container per server                                                       |
| Domains           | Docker hosts: one **Traefik system Docker app** (`role = proxy`), **file provider only** (no `docker.sock`, no labels); the proxy joins routed apps' networks, domains live apart from apps (a route sync worker applies them at once; never an app run, no app restart); Let's Encrypt HTTP-01 now, DNS-01 wildcards later with Traefik holding the token; **tables per runtime** (`docker_application_domains` now, `application_domains` for clusters later) over shared `Features/DomainNames` services; spec `2026-12-05-docker-domains-design.md`                                                                                                                                                                                                                                                                                                                                            | A socket in an Internet-facing container is root on the host; the user's compose is never rewritten; uniqueness per proxy / per cluster; providers swap by implementation |
| Runs/jobs         | DB is the source of truth; runs have an owner + lease; **who runs what is decided only in the DB** (compare-and-swap claim + owner + lease timestamp, renewed while working), **never by in-process state** (static field, singleton `lock`/`SemaphoreSlim`/dictionary, flag): `.claude/rules/jobs.md` "Coordination"                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              | Two CLI processes, replicas or a restart never corrupt state; memory is lost on restart and invisible to another process                                                  |
| Scope             | k3s single node first; multi-node, HA, k8s later (`docs/roadmap.md` 5.7)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           | Model has N nodes from the start                                                                                                                                          |
| Frontend          | React in `frontend/`, shadcn on **Base UI** (no Radix), types from OpenAPI (openapi-typescript), English only, served by the Api                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   | One container / desktop app for the platform                                                                                                                              |
| Auth              | **ASP.NET Core Identity**, same-origin cookie, login required on every host; first run shows a setup page that creates the first `system admin`; three system roles, never deleted: `system admin` (installation-wide) and `admin` / `user` per workspace (`workspace_members`); system admins add further workspace roles (2026-12-16, the same in every workspace; a role is never renamed, because users are given one by name); user → role → permissions (`Permissions` constants `feature.action`; grants of `user` and added roles in `role_permissions`, admins hold all), resolved only by `IWorkspaceAccessService`; endpoints declare theirs with `.RequirePermission`, outsiders get 404; a forgotten password is reset on the host (`TimeOps.Api reset-password`, never an endpoint)                                                                                                                                                                                                                                                                                                                                                                                                                                                                           | One login model for web and desktop; no external auth server; host access is the recovery authorization                                                                   |
| Desktop           | **Tauri v2** shell (`desktop/`), the **unchanged** self-contained Api as sidecar, configured only through settings it already reads (`ASPNETCORE_URLS` on loopback with a port the shell picks, `AllowedHosts`, `/healthz` for readiness, SIGTERM to stop); packaging never changes Api code; no Tauri IPC for any origin; macOS + Linux x64 first (ad-hoc signed until a Developer ID), Windows / Linux arm64 later; git from the system, helm bundled                                                                                                                                                                                                                                                                                                                                                                                                                                            | One backend for container and desktop; small installer with signing and updater built in                                                                                  |
| Order             | Engine + Api + React first, then desktop packaging (phase 2, in progress); CLI later                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               | UI product first; desktop reuses Api + React                                                                                                                              |

Details: `.claude/rules/database.md`, `.claude/rules/jobs.md`, `.claude/rules/provisioning.md`, `.claude/rules/sources.md`,
`.claude/rules/desktop.md`, `.claude/rules/docker.md`.

## Commands

```bash
cd backend
dotnet build TimeOps.slnx
dotnet run --project Src/TimeOps.Cli -- --help
dotnet run --project Src/TimeOps.Api                          # once: cp appsettings.Sample.json appsettings.json, set Encryption:MasterKey
dotnet test --solution TimeOps.slnx                          # SQLite
TIMEOPS_TEST_DB_PROVIDER=postgres dotnet test --solution TimeOps.slnx   # same tests on Postgres
```

```bash
cd frontend
pnpm install && pnpm dev                      # pnpm 10.34.9 (packageManager); Vite proxies /api and /hubs
pnpm lint && pnpm typecheck && pnpm test && pnpm build
```

```bash
docker build -f deploy/docker/Dockerfile -t timeops .      # the platform image; releases: publish a GitHub Release vX.Y.Z (docs/releases.md)
```

```bash
sh deploy/desktop/build-sidecar.sh aarch64-apple-darwin    # desktop: Api + helm into desktop/src-tauri/binaries
pnpm -C desktop install && pnpm -C desktop tauri build --bundles app
cd desktop/src-tauri && cargo test -- --include-ignored     # shell tests (+ the real Api)
```

Migrations must be added for **both** providers (see `.claude/rules/database.md`).

## Git

- **Agents never commit, amend, merge or push.** Leave every change uncommitted in the working tree; the user
  reviews the diff and commits. This overrides any skill or workflow step that says "commit".

## Security rules

- **Read `.claude/rules/secure-coding.md` before writing code that takes a value from outside**: injection (SQL, commands, arguments,
  templates, headers, prompts), XSS, CSRF, SSRF, paths and archives, limits, access, and how to test them like an attacker.
  Check in the form (message only), in the Api validator and in the engine that uses the value (the real barrier).
- Never log secrets: SSH keys, sudo passwords, step outputs marked `sensitive`, GitHub keys/tokens, registry passwords.
- Pin SSH host keys; refuse to connect when a fingerprint changes.
- User input reaches remote commands only as environment variables, never by string concatenation. Exception: the
  interactive terminal (`/hubs/terminal`: SSH on a server, exec in a pod) forwards the user's keystrokes to a PTY they
  drive; TimeOps builds no command from them (the pod shell's command is a fixed constant). Terminal input and output are never logged or stored.
- Verify GitHub webhook signatures with `CryptographicOperations.FixedTimeEquals`; verify the Manifest-flow `state`.
- Pass registry passwords via stdin; use BuildKit `--secret`, never build args, for secrets.
- Mounting `docker.sock` equals root on the host; buildkitd TCP has no auth (cluster-only + NetworkPolicy/mTLS).
- The security plan is `docs/security.md`: work on a security item (`SEC-xx`) updates its status there in the same change.
