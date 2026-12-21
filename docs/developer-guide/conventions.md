# Conventions

The rules a reviewer checks. When you are unsure, look at a finished feature: servers and workspaces are good examples.

## General

- Everything in the repository is in English.
- One change per pull request; touch as little existing code as possible.
- No magic strings: a value with a meaning is a constant next to the type that owns it.
- Settings are validated when the application starts; a wrong value stops the start.

## Backend

A feature is spread over the layers like this:

```
TimeOps.Domains/Entities/Server.cs                       entity and its constants
TimeOps.Domains/Repositories/IServerRepository.cs        repository interface
TimeOps.Contracts/Servers/ServerContracts.cs             requests and responses
TimeOps.Application/Features/Servers/                    IServerService, Validators/, ServerErrors, ServerMappings
TimeOps.Infra/Services/Servers/ServerService.cs          service
TimeOps.Infra/Repos/ServerRepository.cs                  repository
TimeOps.Infra/Configurations/ServerConfiguration.cs      EF Core mapping
TimeOps.Api/Endpoints/ServerEndpoints.cs                 endpoints
```

**Entities** have private setters, a constructor that validates, and methods for what can happen to them. IDs are
`Guid.CreateVersion7()`. The current time is a parameter, never read inside the entity.

**Services** have one method per use case. The first step validates the request with its FluentValidation validator, the
last saves once. A service never uses `AppDbContext`; it calls repositories. Classes named `*Service` and `*Repository`
are registered by convention, so there is no registration to add.

**Repositories** have named methods (`FindAsync`, `ListAsync`, `NameExistsAsync`) that take the `workspaceId` first. They
return entities or simple values, and hold no business rules. An object of another workspace is "not found".

**Endpoints** implement `IEndpoint`, live under `/api/v1`, declare the permission they need with `.RequirePermission`, and
return `ApiResults.FromResult(...)`.

**Secrets** are encrypted and decrypted only through `ISecretProtector`. **Cached data** goes through `ICacheService`,
and a cache never decides anything.

### API errors

Every error has the same shape:

```json
{ "success": false, "traceId": "…", "error": { "code": "WORKSPACE_NOT_FOUND", "message": "…", "details": null } }
```

- `code` is the contract: it never changes once released, and clients check it instead of `message`. `details` holds the
  messages per field when validation fails. `traceId` is the id in the logs.
- Errors come from the feature's catalog (`WorkspaceErrors.LastWorkspace`), never written where they happen. Services
  **return** them; exceptions are for bugs.
- Status codes: 400 invalid input, 403 not allowed, 404 missing or not visible, 409 conflicts with the current state.
- A new code is documented in [`docs/api/`](../api/) with the endpoint that returns it.

## Database

The schema is described in [database.md](../database.md); update it with every new table, column or index.

- **Both databases:** no PostgreSQL-only features (`jsonb`, arrays, `ILike`, `SKIP LOCKED`) and no provider-specific SQL.
- **Time** is `DateTime` in UTC from `TimeProvider`, in properties named `...At`. No `DateTimeOffset`, no `DateTime.Now`.
- **Every text column has a maximum length**, from one constant used by the entity, the validator and the mapping.
- **Foreign keys inside a workspace cascade.** "Cannot delete, still in use" is a check in the service that answers 409.
- Check that a new query has an index.

A model change needs a migration **for both databases, with the same name**:

```bash
cd backend
dotnet tool restore
dotnet ef migrations add AddServerNotes --project Src/TimeOps.Migrations.Sqlite
dotnet ef migrations add AddServerNotes --project Src/TimeOps.Migrations.Postgres
```

## Runs and background work

A **run** is long work a user can follow: provisioning, a build, a deploy, a pipeline.

- **The table is the source of truth.** A run is saved before the work starts:
  `Queued → Running → Succeeded | Failed | Cancelled | Interrupted`.
- **The database decides who runs what.** A worker claims a run with one conditional update, writes its owner and a lease
  time, and renews the lease while it works. Never use a `static` field, a lock or a list in memory for this: it is lost on
  restart and invisible to another process.
- **An expired lease means the worker died**: the run becomes `Interrupted`. It is never run again by itself, because it may
  have stopped half-way; the user starts a new one.
- Every external command gets a timeout and the run's `CancellationToken`.
- Work that follows a change and has no run of its own (such as rewriting proxy routes) goes through the
  [outbox](../outbox.md).

## Frontend

React, TypeScript, TanStack Router and Query, Tailwind, and shadcn components on **Base UI** (never Radix). The look is
described in [ui.md](../ui.md).

- **Types** come from the Api (`pnpm gen:api`); never write by hand what the Api already describes.
- **Data:** one service per resource in `src/services/api/`, its TanStack Query hooks in `src/hooks/api/`. No mock data in
  `src/`, except in tests.
- **Components:** use the ones in `src/components/ui/` and `src/components/shared/` (`PageHeader`, `PageTabs`,
  `ConfirmDialog`, `LoadingSkeleton`, `IconButton`) before writing your own.
- **Lists** are searched, sorted and paged by the Api, with the state in the URL. Cluster resource pages and the file browser
  are the exception: they get the whole list, up to a limit, and work on it in the browser.
- **Colours** come from the theme tokens in `src/index.css`, never hex values or Tailwind palette classes: light and dark must
  both work. Sizes and corners come from the shared components.
- **Errors:** a failed action shows a toast by itself; a failed query shows its error in the page.
- **Permissions** are checked by the Api only. The UI shows the Api's answer.

Next: [Secure coding](secure-coding.md).
