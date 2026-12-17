---
paths:
  - "backend/Src/TimeOps.Domains/**/*.cs"
  - "backend/Src/TimeOps.Infra/**/*.cs"
  - "backend/Src/TimeOps.Migrations.*/**/*.cs"
  - "backend/Src/TimeOps.Cli/**/*.cs"
  - "backend/Src/TimeOps.Api/**/*.cs"
  - "backend/Core/TimeOps.EfCore.Extensions/**/*.cs"
---

# Database rules (SQLite + Postgres)

Every model and query must work on **both** providers: the CLI runs SQLite, the Api may run Postgres.

## Schema docs and multi-tenancy

- `docs/database.md` (ERD + tables + indexes with the query each one serves) is updated in the same change as any
  new table, column or index.
- The workspace is the tenant: every business table has `workspace_id`, every query filters by it, every Api route
  is scoped by `{workspaceId}`. Installation-level tables have none: Identity's `users`/`roles`/`user_roles`/...
  (global users and roles), `user_two_factor` / `user_recovery_codes` (owned by a user), `data_protection_keys`, `security_rules`, and `api_tokens` / `api_token_workspaces` (owned by a user).
- Identity tables are renamed (`users`, not `asp_net_users`) and their keys/indexes named by
  `IdentityTables.ApplyNaming`; `users.lockout_end` stays Identity's `DateTimeOffset?` (the one exception to the UTC
  `DateTime` rule; never queried or sorted).
- Child → parent references inside a workspace use a composite FK `(workspace_id, parent_id)` → parent alternate key
  `(workspace_id, id)`, so cross-workspace references are impossible in the database.
- **Foreign keys inside a workspace are `Cascade`**, never `Restrict` / `NoAction`: Postgres checks those as soon as
  the parent row is deleted, before the child's own cascade from the workspace, so deleting a workspace fails. "Cannot
  delete while in use" is a service check returning a 409 (`SERVER_IN_CLUSTER`, `CLUSTER_HAS_APPLICATIONS`).
  `WorkspaceDeleteTests` deletes a workspace holding every kind of row; extend it when adding a table.
- On startup, after migrations, create the `Default` workspace (slug `default`) when none exists; idempotent.
- Secrets: only through `ISecretProtector` (scope = workspace id + purpose); store ciphertext only; never return
  secrets.
- **Every string column has a max length** (`HasMaxLength` from a constant on the entity), JSON and ciphertext
  included; no unbounded `text`/`max` columns. SQLite does not enforce lengths, so the entity and validator check the
  same constant.
- **Review indexes for every new entity or query**: unique constraints, composite FK alternate keys, an index per
  foreign key, one per list/filter query; document each with the query it serves in `docs/database.md`.
  The key ring is stored in the database (`data_protection_keys`) for now; known limitation in `docs/database.md`.
- Enums are stored as lowercase strings; JSON snapshots that are never queried by field are `text` columns.

## Provider selection belongs to the host

`TimeOps.Infra` exposes `AddTimeOpsData(Action<DbContextOptionsBuilder> configure)` and never reads a provider
setting itself.

```csharp
// TimeOps.Cli: SQLite only, no provider setting
services.AddTimeOpsData(o => o.UseSqlite($"Data Source={dbPath}",
    x => x.MigrationsAssembly("TimeOps.Migrations.Sqlite")));

// TimeOps.Api: Database:Provider = sqlite | postgres, unknown value = startup failure
services.AddTimeOpsData(o => _ = provider switch
{
    "postgres" => o.UseNpgsql(cs, x => x.MigrationsAssembly("TimeOps.Migrations.Postgres").EnableRetryOnFailure()),
    "sqlite"   => o.UseSqlite(cs, x => x.MigrationsAssembly("TimeOps.Migrations.Sqlite")),
    _ => throw new InvalidOperationException($"Database:Provider '{provider}' is not supported.")
});
```

- CLI database: `~/.timeops/timeops.db`, directory created if missing, migrated on start.

## Migrations

- Migrations are provider-specific. After any model change, add the migration **twice**, once per project
  (`TimeOps.Migrations.Sqlite`, `TimeOps.Migrations.Postgres`), with the same name.
- The design-time factory takes the provider as an argument.

## Date and time

- Use `DateTime` in **UTC** for every timestamp. Never `DateTimeOffset`, never `DateTime.Now`.
- Get "now" from `TimeProvider` (`time.GetUtcNow().UtcDateTime`) so tests can control it.
- Name timestamp properties `...At` (`CreatedAt`, `StartedAt`, `FinishedAt`).
- `AppDbContext.ConfigureConventions` applies `UtcDateTimeConverter` to `DateTime` and `DateTime?`. SQLite returns
  `Kind = Unspecified`; without the converter JSON loses the `Z` and Npgsql rejects the value on write.

```csharp
public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
```

## Portable model and queries

- No Postgres-only features in the shared model: no `jsonb`, arrays, `citext`, `ILike`, advisory locks,
  `FOR UPDATE SKIP LOCKED`, or raw provider-specific SQL.
- JSON: store as text or use owned types with `.ToJson()`.
- Case-insensitive lookups: add a normalized column (e.g. `NormalizedName`); `LIKE` differs between providers.
- Avoid `decimal` in queries that compare or sort (SQLite stores it as text).
- Concurrency tokens: an explicit property (`Guid` / version) marked `IsConcurrencyToken()`, not Postgres `xmin`.
- Multi-step writes: `IRepository<T>.ExecuteInTransactionAsync(...)` (works with both execution strategies).

## SQLite specifics

- Enable WAL (`PRAGMA journal_mode=WAL`) and a busy timeout at startup: several CLI processes may share the file.
- **SQLite = single instance** for the Api. Running more than one Api replica requires Postgres.
- Creating the Postgres database when missing is Npgsql-only code; keep it in the Api's Postgres branch.

## Tests

Integration tests must pass on both providers (CI matrix; SQLite uses a temp file).
