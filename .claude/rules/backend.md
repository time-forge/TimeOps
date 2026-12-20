---
paths:
  - "backend/Src/**/*.cs"
  - "backend/Core/**/*.cs"
---

# Backend code conventions

Layering and project boundaries are in `AGENTS.md`; database rules in `.claude/rules/database.md`; schema in
`docs/database.md`. This file is how each layer is written.

## Feature layout

```
TimeOps.Domains/Entities/Server.cs                     aggregate root + its constants
TimeOps.Contracts/Servers/ServerContracts.cs            AddServerRequest, ServerResponse
TimeOps.Application/Features/Servers/IServerService.cs   use cases of the area (interface, one method each)
TimeOps.Application/Features/Servers/Validators/        AddServerRequestValidator
TimeOps.Application/Features/Servers/ServerErrors.cs    error catalog (Codes constants + AppError factories)
TimeOps.Application/Features/Servers/ServerMappings.cs  entity → response
TimeOps.Infra/Services/Servers/ServerService.cs         implementation (sealed; repositories and ports only)
TimeOps.Domains/Repositories/IServerRepository.cs       repository interface (domain port)
TimeOps.Infra/Repos/ServerRepository.cs                 repository implementation
TimeOps.Infra/Configurations/ServerConfiguration.cs     EF mapping (lengths, indexes, FKs)
TimeOps.Api/Endpoints/ServerEndpoints.cs                minimal API
```

## Domain entities

- Aggregate roots derive from `AggregateRoot`: private setters, a validating constructor, a private parameterless
  constructor for EF, explicit behaviour methods (`TrustHostKey`, `RecordFacts`) instead of setters.
- Exception: `User` and `Role` derive from Identity's `IdentityUser<Guid>` / `IdentityRole<Guid>` (single
  inheritance). They still use `Guid.CreateVersion7()`, UTC `...At` timestamps and max length constants.
- Business rules (state transitions, invariants) live in entity methods; services orchestrate.
- **Every string property has a max length constant on the entity** (`public const int NameMaxLength = 200;`). The
  same constant is used by the EF configuration, the validator and the entity's own guard. No unbounded strings.
- Time comes in as a parameter (`DateTime now` from `TimeProvider`), never `DateTime.UtcNow` inside the entity.

## Repositories (standard)

**Where:** one repository per aggregate root. Interface in `TimeOps.Domains/Repositories/` (next to the aggregate,
extends `IRepository<T>` from `Core/TimeOps.EfCore.Extensions`); implementation in `TimeOps.Infra/Repos/`, sealed,
named `XxxRepository`, auto-registered (Scrutor: sealed `*Repository` → matching interface, scoped). Child entities
(cluster nodes, run steps) go through their aggregate's repository: no repository per child table.

```csharp
// TimeOps.Domains/Repositories/IServerRepository.cs
public interface IServerRepository : IRepository<Server>
{
    /// <summary>Tracked (for updates); null when missing or in another workspace.</summary>
    Task<Server?> FindAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    Task<IReadOnlyList<Server>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptServerId, CancellationToken ct);

    Task<bool> IsCredentialInUseAsync(Guid workspaceId, Guid credentialId, CancellationToken ct);
}

// TimeOps.Infra/Repos/ServerRepository.cs
public sealed class ServerRepository(AppDbContext db) : Repository<Server>(db), IServerRepository
{
    public Task<Server?> FindAsync(Guid workspaceId, Guid serverId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(s => s.WorkspaceId == workspaceId && s.Id == serverId, ct);

    public async Task<IReadOnlyList<Server>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(s => s.WorkspaceId == workspaceId).OrderBy(s => s.Name).ToListAsync(ct);
    ...
}
```

Identity entities (`User`, `Role`) are read and written through `UserManager<User>` / `RoleManager<Role>`
(Identity's store abstraction, not ASP.NET). A query those managers lack (e.g. "does any user exist") becomes a named
method on `IUserRepository` (Domains/Repositories, no `IRepository<T>` base, no workspace id); services never query
`UserManager.Users` with EF. Exception: the roles system admins manage go through `IRoleRepository`, whose `Try...` writes
turn a taken name or a role in use into a result;
and a user's authenticator key and recovery codes (`UserTwoFactor`, `UserRecoveryCode`): plain classes keyed by the user's id,
not aggregate roots, through `ITwoFactorRepository` (no `IRepository<T>` base).

Rules:

- **Tenant scoping lives in the repository:** every method that reads workspace data takes `workspaceId` first and
  filters by it, even when looking up by id (a server of another workspace is "not found"). Services never write
  `Where(x => x.WorkspaceId == ...)`. Exceptions: `IWorkspaceRepository` (the tenant root takes its own id),
  `IRoleRepository` and `IRolePermissionRepository` (installation-level: a role id), `ISecurityRuleRepository` (installation-level: a rule id), `IUserRepository`, `ITwoFactorRepository` and `IApiTokenRepository` (installation-level: user id instead of workspace id; `FindByHashAsync`
  is the access-token authentication lookup), `IWorkspaceMemberRepository.ListRolesAsync` (one user's roles in many
  workspaces), and the
  monitoring worker's `IServerRepository.ListMonitoringTargetsAsync` / `DeleteSamplesBeforeAsync` (all workspaces,
  returning only ids or deleting by age; each server is then loaded with its workspace id), and the run worker's
  `IRunRepository.ListQueuedIdsAsync` / `InterruptExpiredAsync` / `TryClaimAsync` / `RenewLeaseAsync` /
  `FindForExecutionAsync` (by run id, after a claim), and the same worker methods of `IAppRepository`
  (`ListQueuedRunIdsAsync`, `InterruptExpiredRunsAsync`, `TryClaimRunAsync`, `RenewRunLeaseAsync`,
  `FindRunForExecutionAsync`, `IsRunActiveAsync`: the source cache's owner check), the same worker methods of
  `IDockerAppRepository` (`ListQueuedRunIdsAsync`, `InterruptExpiredRunsAsync`, `TryClaimRunAsync`, `RenewRunLeaseAsync`,
  `FindRunForExecutionAsync`), the same worker methods of `IBuildRunRepository` (`ListQueuedIdsAsync`, `InterruptExpiredAsync`,
  `TryClaimAsync`, `RenewLeaseAsync`, `FindForExecutionAsync`, `IsActiveAsync`: the source cache's owner check), the same worker methods of `IPipelineRunRepository`
  (`ListQueuedIdsAsync`, `InterruptExpiredAsync`, `TryClaimAsync`, `RenewLeaseAsync`, `FindForExecutionAsync`), and the secret-apply sequencer's `IWorkspaceSecretRepository.ListPendingApplyClusterIdsAsync` /
  `FindNextPendingApplyItemAsync` (all workspaces; each item carries its workspace id, used for every later call).
  The startup credential move's `ISourceRepositoryRepository.ListWithLegacyTokenAsync` (all workspaces, startup only;
  each repository's own workspace id scopes the credential it gets). The health worker's
  `IAppRepository.ListHealthTargetsAsync` / `IDockerAppRepository.ListHealthTargetsAsync` (workspace id, app id, deployed;
  each check then uses its workspace id) and
  `IAppHealthRepository.ListKeysAsync` / `DeleteByIdsAsync` (the prune). `ISettingRepository.FindAsync(null, key)`
  (installation-wide settings sections belong to no workspace). The Docker route sync worker's
  `IDockerAppRepository.ListHostsWithPendingRoutesAsync` (all workspaces, ids only; the sweep enqueues one outbox message
  per host with its workspace id) and `IDockerHostRepository.TryClaimRouteSyncAsync` / `ReleaseRouteSyncAsync` (the per-host lease, by
  host id after the listing). The certificate worker's `IDockerAppRepository.ListHostsWithDueCertificatesAsync` (all
  workspaces, workspace and host ids only; each host is then checked with its workspace id). The outbox worker's
  `IOutboxMessageRepository` methods (`ListDueAsync`, `TryClaimAsync`, `RenewAsync`, `CompleteAsync`, `ReleaseAsync`,
  `ReleaseExpiredAsync`, `FailGroupAsync`, `FailExhaustedAsync`, `DeleteProcessedAsync`: all workspaces, by claim
  token or group; each handler then works with the message's workspace id).
  `IRunRepository.TryAddAsync`, `IAppRepository.TryAddRunAsync`, `IDockerAppRepository.TryAddRunAsync`, `IBuildRunRepository.TryAddAsync` and `IPipelineRunRepository.TryAddAsync` save
  themselves to turn the one-active-run index violation into a result.
- **Services use named methods only.** They never call `Query()` / `QueryNoTracking()` or compose LINQ on an
  `IQueryable`, and never inject the generic `IRepository<T>`: a missing query becomes a new, named repository
  method. (Inherited members services may use: `AddAsync`, `Delete`, `SaveChangesAsync`.)
- **Names say the question:** `FindAsync` (one, tracked, null when missing), `ListAsync` (many, no tracking),
  `XxxExistsAsync` / `IsXxxInUseAsync` (bool), `CountAsync`. No `GetAll`, no `Get` that throws.
- **Tracking:** `FindAsync` returns tracked entities (the service changes them and calls `SaveChangesAsync`);
  list and existence queries use `AsNoTracking()`.
- **Types:** take and return entities or primitives, never Contracts DTOs (the Domain does not reference Contracts;
  services map to responses). Lists are `IReadOnlyList<T>`. Every method takes a `CancellationToken` (no default).
- **No business rules** in repositories (no validation, no status changes, no errors): they answer queries.
- **Unit of work:** one `DbContext` per scope; the service method calls `SaveChangesAsync` once per use case.
- **Sorting a list:** `query.OrderByProperty(filter.SortBy ?? nameof(Entity.Default), filter.Descending).ThenBy(e => e.Id)`
  (`Core/TimeOps.EfCore.Extensions/Queries`, `EF.Property`). `sortBy` is the response field name (camelCase); no
  allowlist and no per-entity `switch` (agreed: a wrong name fails with 500, the frontend sends only known fields).
- **Indexes:** every new query is checked against the indexes in `docs/database.md` (add one if needed, see
  "EF configuration").

## Services (use cases)

**Application holds the contract, Infra holds the implementation**:

| Project | Holds |
|---|---|
| `TimeOps.Application/Features/{Feature}/` | `IXxxService`, validators, `XxxErrors`, `XxxMappings` |
| `TimeOps.Application/Services/` | interfaces of logic shared by several features (`IWorkspaceSlugService`) |
| `TimeOps.Application/Abstractions/` | ports for external systems (`ISecretProtector`, `IRemoteShell`, ...) |
| `TimeOps.Infra/Services/{Feature}/` | `public sealed class XxxService(...) : IXxxService` (business services) |
| `TimeOps.Infra/Repos/`, `TimeOps.Infra/{Adapter}/` | repositories and technical adapters (EF, Data Protection, SSH.NET) |

Rules:

- One method per use case (`Task<Result<T>> CreateAsync(CreateXxxRequest request, CancellationToken ct)`),
  constructor injection, no mediator library.
- **Business services never inject `AppDbContext`, `DbSet` or other EF types**, although they share the Infra
  project with them: data goes through the Domain repositories (tenant scoping, named queries) and everything else
  through ports. Only repositories and adapters touch EF, Data Protection, SSH.NET, ... (`convention-reviewer`
  checks `Infra/Services/` for `AppDbContext`).
- Split services by area, not one per entity with everything in it (`IServerService` for CRUD,
  `IServerConnectionService` for connect/trust/facts, `IClusterProvisioningService` for plan/apply).
- Registration is by convention: sealed classes named `*Service` or `*Repository` in Application and Infra are
  registered as their matching interface, scoped (Scrutor, `InfraSetup.AddTimeOpsServices`).
- First line of every command method validates the request:
  `if (!validation.IsValid) return AppError.Validation(validation);`. All failures follow "Errors" below.
- The service method calls `SaveChangesAsync` once (unit of work).
- In-process state that outlives a scope (run log buffer, run cancellation, live terminal sessions) is a port in
  `TimeOps.Application/Abstractions/` with an `InMemory*` implementation registered by hand as a singleton in
  `InfraSetup` (`IRunLogBuffer`, `ITerminalSessions`, `IServerFileSessions`). Work that continues after a scoped service returns (the
  terminal output pump) uses only singletons.
- **Never coordinate work in memory**: no `static` field, singleton `lock`/`SemaphoreSlim`, set of "running" ids or
  flag to decide "one at a time" / "already running" / "claimed". That is a DB claim with owner + lease timestamp
  (compare-and-swap `ExecuteUpdateAsync`), renewed while working: `.claude/rules/jobs.md` "Coordination". The
  in-process state above holds data (buffers, sessions), never the decision who runs what.
- Shared logic used by several services (slug generation, bootstrap): interface in `TimeOps.Application/Services/`,
  implementation in `TimeOps.Infra/Services/{Feature}/`, injected like any other service.

## Errors (standard)

Every failure a client can see has the same shape and comes from one place.

**Response** (`ApiResults`): `{ "success": false, "traceId": "<W3C trace id>", "error": { "code", "message", "details" } }`
with the HTTP status of the error. `code` is the contract: stable, UPPER_SNAKE_CASE, documented; clients branch on
it, never on `message` (which may change). `details` only for validation (camelCase field → messages). `traceId` is
the W3C trace id (`ApiResults.TraceId`), the same id as in the logs.

**One error type:** `AppError` (`TimeOps.Application/Common/AppError.cs`, a FluentResults `Error`) with
`StatusCode`, `Code`, `Message`, `Details`. Factories: `BadRequest`, `Forbidden`, `NotFound`, `Conflict`,
`Internal`, `WithStatus` (other statuses, e.g. 502), `Validation(validationResult)`.

**One catalog per feature:** `XxxErrors` next to the service, codes as constants, factories using them:

```csharp
public static class WorkspaceErrors
{
    public static class Codes                       // stable: never change a value once released
    {
        public const string NotFound = "WORKSPACE_NOT_FOUND";
        public const string LastWorkspace = "WORKSPACE_LAST";
    }

    public static AppError NotFound(Guid workspaceId) =>
        AppError.NotFound(Codes.NotFound, $"Workspace '{workspaceId}' was not found.");

    public static AppError LastWorkspace =>
        AppError.Conflict(Codes.LastWorkspace, "The last workspace cannot be deleted.");
}
```

Shared errors (validation, concurrency, framework statuses, internal) live in `CommonErrors`.

**Usage:** return the catalog entry; FluentResults turns an `Error` into a `Result`/`Result<T>`:

```csharp
if (workspace is null) return WorkspaceErrors.NotFound(workspaceId);
if (await workspaces.CountAsync(ct) <= 1) return WorkspaceErrors.LastWorkspace;
if (!validation.IsValid) return AppError.Validation(validation);
return workspace.ToResponse();                      // success value → Result<T> too
```

Rules:

- **Codes are constants** in the catalog's `Codes` class: `UPPER_SNAKE_CASE`, prefixed by the feature
  (`WORKSPACE_`, `SERVER_`), unique across the Api. Never derive a code from a C# member name (a rename would
  silently change the contract).
- **Never create an error at a call site**: no `Result.Fail("text")`, no `AppError.Conflict("X", "...")` inside a
  service, no `new Error(...)`. Add an entry to the catalog and return it. A non-`AppError` error reaching the Api is
  answered as 500 `INTERNAL_ERROR` on purpose.
- Pick the status by meaning: 400 invalid input, 403 not allowed, 404 missing (or not visible in this workspace),
  409 conflicts with current state, 422 is not used, 5xx only for real failures (e.g. 502 when a remote server fails).
- Messages are English, user-facing, without secrets, internal names or stack traces. Parameters go through the
  factory (`NotFound(id)`), never `string.Format` at the call site.
- Services return errors; they do not throw for business rules. Exceptions are for bugs and framework failures and
  go to the global `ApiExceptionHandler` (`Extensions/ExceptionHandling.cs`): `BadHttpRequestException` → its status
  (malformed JSON, missing body), `DbUpdateConcurrencyException` → 409, client aborts → 499 without body, anything
  else → 500 `INTERNAL_ERROR` (details only in the log). Bare status responses (unknown route 404, 405, 415) also
  get the envelope via `CommonErrors.ForStatus`.
- Every new code is documented for the frontend in `docs/api/` with the endpoint that returns it.

## No magic strings

String (and other) literals appear **only in constant declarations** (`const`/`static readonly`) or in the one
catalog that owns them (error messages in `XxxErrors`, validation messages in validators). Everything else
references the constant: error codes, routes, operation names, table names, config keys, provider names,
separators, policy names, claim types. Exceptions: log message templates, exception messages for bugs
(`throw new InvalidOperationException(...)`), interpolated values built from constants, and generated migrations.

## Secrets: always `ISecretProtector`

```csharp
public interface ISecretProtector
{
    string Encrypt(string plaintext, SecretScope scope);
    string Decrypt(string ciphertext, SecretScope scope);
}

public readonly record struct SecretScope(Guid WorkspaceId, string Purpose); // e.g. SecretPurposes.Credential
```

- **Every secret goes through `ISecretProtector`.** Nothing else may reference `IDataProtectionProvider` (or any
  crypto API) for secrets; the only implementation using it is `DataProtectionSecretProtector` in `TimeOps.Infra`.
- The scope binds ciphertext to its workspace and purpose (`SecretPurposes` constants): ciphertext copied to another
  workspace or column does not decrypt.
- Ciphertext is versioned: `<scheme>:<payload>` (today `dp1:`). `Decrypt` dispatches on the prefix, so a new
  algorithm adds a scheme and old rows keep working until they are re-encrypted. Replacing Data Protection means
  writing one new implementation, nothing else.
- The key ring (`data_protection_keys`) is encrypted with the **master key** (`Encryption:MasterKey`; env
  `Encryption__MasterKey`, scrubbed from the process environment once read by `EncryptionConfig.ScrubProcessEnvironment`
  so child processes never inherit it; never in a committed `appsettings*.json`): `MasterKeyXmlEncryptor` / `MasterKeyXmlDecryptor` (AES-256-GCM, `MasterKeyCipher`) in
  `Infra/Security`, the key only through `IMasterKeySource`, plain keys of older databases encrypted on start by
  `KeyRingProtection` (which also stops the start on a wrong key). Never log the key; log its id (`MasterKey.Id`) only.
  Spec: `docs/superpowers/specs/2026-11-23-master-key-design.md`.
- JSON secrets use the extension methods `EncryptJson<T>` / `DecryptJson<T>` on `ISecretProtector`.
- Plaintext secrets never reach logs, exceptions, responses or step output.
- Exception: **one-way hashes of random tokens** (access tokens, `ApiTokenValues`: SHA-256, never decrypted) use the
  crypto API directly; there is nothing to protect reversibly.

## Audit log

- Actions people should be able to trace (changes, deletes, secret reveals) call
  `IAuditService.RecordAsync(new AuditEntry(...), ct)` (`TimeOps.Application/Services`) **after** their own save. It
  saves the event itself and logs, never throws, a failure. Reads that expose secret values are recorded **before**
  the values are returned. Plain reads, lists and polling are not audited. Sending a library credential's secret to
  a host or URL the user names (a test) is recorded **before** it is sent (`credential.use`, `CredentialAudit.Used`:
  purpose + destination). Entries shared by several services are built in one place (`CredentialAudit`, `ServerAudit`).
- `action` is a constant of `AuditActions` (Domains, next to `AuditEvent`); add new ones there, never a literal.
  `target_key` is stable across recreation (`Kind/namespace/name`, or the entity id).
- `Details` names things (keys, replicas, ids), **never values or secrets**.
- The actor comes from `ICurrentActor` (Api: the request's user; workers and CLI: none, stored as `System`); services
  do not pass actor strings for auditing.
- Table, columns and indexes: `docs/database.md` `audit_events`. Reads (later) are newest first only, keyset cursor, a
  time range on every query.

## EF configuration

- One `IEntityTypeConfiguration<T>` per entity in `TimeOps.Infra/Configurations/`; snake_case table and column
  names; enums `HasConversion<string>()` stored lowercase.
- **Every string column has a max length**, including JSON and ciphertext columns (sized for their content). No
  `text`/`max` columns. Entity columns: `HasMaxLength(Entity.XxxMaxLength)` in the configuration. Columns of a shared
  base class (audit columns of `AuditedEntity`: `CreatedBy`, `UpdatedBy`) carry `[MaxLength(...)]` on the base
  property once; entity configurations never repeat them.
- Required/optional comes from nullability (`string` vs `string?`, nullable reference types are on); `IsRequired()`
  and `[Required]` are not needed.
- **Every entity's indexes are reviewed when it is added or a query is added**: unique constraints, composite FK
  alternate keys `(workspace_id, id)`, an index for each foreign key (Postgres does not create them), and one for
  each list/filter query. Document each index with the query it serves in `docs/database.md`; drop indexes no query
  needs.

## Cache (`ICacheService`)

- Cached reads go through `ICacheService` (`Core/TimeOps.Caching`): `GetOrCreateAsync(key, factory, new CacheEntry(ttl), ct)`,
  `RemoveAsync`, `RemoveByTagAsync`. Never inject HybridCache, `IMemoryCache` or `IDistributedCache`, and never write a
  cache of your own (dictionary + timestamps, an injected clock): expiry and single flight belong to the library.
- One exception, older than this rule: `InMemoryChartIndexCache` (Helm repository indexes and chart files). `ChartService`
  revalidates an expired index with its ETag, so it needs the expired value, which `ICacheService` no longer returns; a
  large index may also pass HybridCache's default size limit (1 MB per entry). Not a pattern for new code.
- The provider is host configuration (`Cache:Provider` = `memory` default | `redis`, `Cache:Redis:ConnectionString`), read
  once at start by the Api (`Configs/CacheConfig.cs`); a bad value stops the start. Not a runtime setting.
- Cached values are immutable records or arrays that serialize with System.Text.Json (with Redis they leave the
  process); no secret is ever cached. Keys start with the feature's prefix and the scope (host, workspace) and are
  built in one place next to the TTL (`DockerContainerKey.StatsCacheKey`); hash long parts.
- A factory that fails throws: nothing is cached, the caller maps the exception to its error. A cache decides nothing
  (`.claude/rules/jobs.md` "Coordination"): losing an entry costs one more read.
- Tests do not control cache time: a recording `ICacheService` decorator (`Infrastructure/Fakes/RecordingCacheService`)
  checks the key and the entry; behaviour ("the second call does not reach the host") runs on the real cache.

## Settings (`ISettingsService`)

- One service for runtime settings: `ISettingsService` (`Application/Features/Settings`), `SettingsService` (Infra). One
  method per area returning a record with the values (`GetUiSettings()`, `GetHealthCheck()`, …). Services, workers and
  endpoints read settings **only** through it: no `IOptions<T>` of a runtime setting and no tuning constant in a service.
- Today it reads an appsettings section (bound and validated with `AddOptions<T>().Validate(...).ValidateOnStart()`),
  else the defaults declared next to the record. Read it when needed (per call, per worker round), never copy a value
  into a constructor field.
- **Settings stored in the database live in the one `settings` table** (spec `2026-12-08-settings-table-design.md`),
  never in a table or entity per feature (exception: `security_rules`, many ordered rows with a switch and an audit trail each): one row per section and scope (`workspace_id` null = installation-wide),
  `value` = the JSON of the section's record. A section is declared once in `SettingSections`
  (`SettingSection<T>(Key, Scope, Defaults, IsValid)`; keys are stored, never renamed) and read / saved only through
  `ISettingValueService` (merge over the defaults field by field, invalid value → defaults, or the section's `Unreadable` where the default
  would switch a protection off, `change_token` check →
  409 `CONCURRENCY_CONFLICT`, audit `settings.update` with the changed field names). A new field is a record property,
  not a migration. Secrets never go in `value`: store a `credential_id`.
- Typed per-section methods for the UI sit in an area service (`IWorkspaceSettingsService.GetNavigationAsync` /
  `UpdateNavigationAsync`, validator first); endpoints are typed per section (`/workspaces/{id}/settings/navigation`).
  Moving an appsettings area onto the table makes its `ISettingsService` method async (database → appsettings →
  defaults); callers change once, per area.
- Not settings: host config (`Database:*`, `Encryption:*`, URLs / `AllowedHosts`, auth cookie) stays in config /
  environment, read at startup, never stored in the database nor editable in the UI.
- Engines (`TimeOps.Provisioning`, `Kubernetes`, `Sources`, `Docker`) cannot reference Application: Infra reads the
  values from `ISettingsService` and passes them in (parameters or the engine's own options object).
- Existing options (`MonitoringOptions`, `TerminalOptions`, `ProvisioningOptions`, `SourcesOptions`, `HelmOptions`,
  `McpOptions`) move behind it gradually; new settings start there.

## Endpoints (minimal API)

- `public sealed class XxxEndpoints : IEndpoint` maps a route group (`/workspaces/{workspaceId:guid}/servers`), binds
  the request, injects the service, returns `ApiResults.FromResult(http, await service.AddAsync(...))`.
- Routes, tags and operation names are constants on the endpoint class (`Group`, `ById`, `Operations.Create`).
  Every endpoint declares `.WithName(Operations.Xxx)` (OpenAPI `operationId`, used by the generated TS types: part of
  the contract) and `.Produces<ApiResponse<T>>()` for its success shape.
- No business logic, repositories or `DbContext` in endpoints.
- **Access** (`Configs/WorkspaceAuthorization.cs`, `docs/api/permissions.md`): every route with `{workspaceId}` gets the
  membership check by itself (404 for an outsider). A write also declares `.RequirePermission(Permissions.X.Y)`, or
  `.RequireMember()` when it changes nothing; a write that declares neither stops the start. A GET that returns secret
  values declares a permission too. Hub methods name the parameter `workspaceId` and use `[Permission(...)]`.
- **Required two-factor** (`Configs/TwoFactorRequirementConfig.cs`, `docs/api/auth.md`): a user who still has to set it up gets
  403 on every endpoint. Only what they need for the setup is marked `.AllowWithoutTwoFactor()`; never mark anything that
  gives access without a code, like creating an access token.
- What depends on the request or the data (run mode, protected environment, kind of object) is checked in the service with
  `IWorkspaceAccessService.RequireAsync` / `RequireEnvironmentAsync`. Both fail without a user: code a worker also runs
  needs a method of its own without the check (`IAppRunService.StartApprovedAsync`).
- Startup work that touches external resources (migrations, seeding) runs in a hosted service
  (`Workers/DatabaseInitializer`, registered first so it runs before Data Protection reads the key ring).
