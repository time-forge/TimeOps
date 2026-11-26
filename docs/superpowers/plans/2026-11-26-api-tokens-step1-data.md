# API tokens, step 1 (data) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Store personal access tokens: the `ApiToken` aggregate, its repository, EF mapping and migrations on both
providers, documented in `docs/database.md`. No service, endpoint or authentication yet (steps 2–4 of the spec).

**Architecture:** `ApiToken` is an installation-level aggregate (like `User`: no `workspace_id`) owned by a user, with a
child set `ApiTokenWorkspace` for "selected workspaces". Business rules (active, revoke, last-use throttle, scope and
workspace checks) live on the entity; the repository only answers named queries.

**Tech Stack:** .NET 10, EF Core 10 (SQLite + Npgsql), xunit v3 integration tests through `TimeOpsApiFactory`.

**Spec:** `docs/superpowers/specs/2026-11-26-api-tokens-design.md` (sections "Decisions", "Data model", "Components").

## Global Constraints

- **Agents never commit** (AGENTS.md "Git"): every "commit" point below means "leave the change in the working tree".
- `TimeOps.Domains` references only `Core/TimeOps.EfCore.Extensions` and `Microsoft.Extensions.Identity.Stores`.
- UTC `DateTime` everywhere (`...At`), never `DateTimeOffset`; "now" is a parameter on the entity.
- IDs `Guid.CreateVersion7()` (from `AggregateRoot`).
- No magic strings: every literal is a constant on the entity / `ApiTokenScopes` / the configuration class.
- Every string column has a max length from an entity constant; snake_case table names.
- Migrations added **twice**, same name `AddApiTokens`, in `TimeOps.Migrations.Sqlite` and `TimeOps.Migrations.Postgres`:
  `PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH" DOTNET_ROOT=$HOME/.dotnet dotnet ef migrations add AddApiTokens --project Src/TimeOps.Migrations.<P> --startup-project Src/TimeOps.Migrations.<P> -- <sqlite|postgres>`
- Values from the spec: token prefix `tops_`; display prefix length **12**; hash = SHA-256 lowercase hex, **64** chars;
  name max **100**; scopes column max **200**, space-separated; scopes offered `mcp:read`, `mcp:logs` (`mcp:write`
  reserved, not accepted); expiry choices **7, 30, 90, 180, 365** days, default **90**; at most **50** active tokens
  per user; `last_used_at` written at most once per **1 minute**.
- Tests run on SQLite and Postgres (`TIMEOPS_TEST_DB_PROVIDER=postgres`; local Postgres is the `time-postgres` container).

## Review Focus

1. **Name reuse after expiry or revocation**: a user expects "Claude Code" to be free again once the old token is
   revoked or expired. `NameExistsAsync` checks **active** tokens only (not revoked, `expires_at > now`) → Task 2 test.
2. **Same name with different case / spaces**: names are trimmed by the entity; comparison is exact (case-sensitive) on
   both providers, so `"Claude"` and `"claude"` are two names. Pinned by a Task 2 test so SQLite and Postgres agree.
3. **Duplicate workspace ids in the selection** (UI double-submit): the entity de-duplicates instead of failing on the
   composite primary key → Task 1 test.
4. **Timestamps read back from SQLite** come with `Kind = Unspecified` without the converter: `ExpiresAt`,
   `LastUsedAt`, `RevokedAt` must read back as `DateTimeKind.Utc` → Task 2 round-trip test.
5. **Deleting a user or a workspace** must not fail on Postgres and must not widen a token: user delete removes its
   tokens; workspace delete removes only the link row, the token stays "selected" with fewer workspaces → Task 2 tests
   (and `WorkspaceDeleteTests`).

---

### Task 1: `ApiToken` aggregate, `ApiTokenWorkspace`, `ApiTokenScopes`

**Files:**
- Create: `backend/Src/TimeOps.Domains/Entities/ApiToken.cs` (`ApiToken` + `ApiTokenWorkspace`)
- Create: `backend/Src/TimeOps.Domains/Entities/ApiTokenScopes.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/ApiTokenTest/ApiTokenEntityTests.cs` (plain xunit, no factory)

**Interfaces:**
- Produces:
  - `public static class ApiTokenScopes { const string McpRead = "mcp:read"; const string McpLogs = "mcp:logs"; const string McpWrite = "mcp:write"; const char Separator = ' '; static IReadOnlyList<string> Offered /* [McpRead, McpLogs] */; static bool IsOffered(string scope); }`
  - `public sealed class ApiToken : AggregateRoot` with constants `TokenPrefix = "tops_"`, `DisplayPrefixLength = 12`,
    `TokenHashLength = 64`, `NameMaxLength = 100`, `ScopesMaxLength = 200`, `MaxActivePerUser = 50`,
    `DefaultExpiryDays = 90`, `static readonly IReadOnlyList<int> ExpiryDayChoices = [7, 30, 90, 180, 365]`,
    `static readonly TimeSpan LastUseWriteInterval = TimeSpan.FromMinutes(1)`.
  - Constructor `ApiToken(Guid userId, string name, string tokenHash, string displayPrefix, IReadOnlyCollection<string> scopes, bool allWorkspaces, IReadOnlyCollection<Guid> workspaceIds, DateTime expiresAt, string createdBy, DateTime now)`.
  - Properties: `Guid UserId`, `string Name`, `string TokenHash`, `string DisplayPrefix`, `IReadOnlyList<string> Scopes`
    (parsed from a private `string` field mapped to column `scopes`), `bool AllWorkspaces`,
    `IReadOnlyList<ApiTokenWorkspace> Workspaces`, `DateTime ExpiresAt`, `DateTime? LastUsedAt`, `DateTime? RevokedAt`
    (+ `CreatedAt` from the base).
  - Methods: `bool IsActive(DateTime now)`, `void Revoke(DateTime now)`, `bool RecordUse(DateTime now)`,
    `bool HasScope(string scope)`, `bool AllowsWorkspace(Guid workspaceId)`.
  - `public sealed class ApiTokenWorkspace { Guid TokenId; Guid WorkspaceId; }` (internal constructor, private EF one; no `Entity<Guid>` base: the key is the pair).

- [ ] **Step 1: Write the failing tests** (`ApiTokenEntityTests`, `Now = 2026-11-26T08:00Z`, a valid hash = 64 × `'a'`, prefix `"tops_AbCdEfG"`):
  - `Create_Valid_TrimsNameAndKeepsValues`: name `"  Claude Code  "` → `"Claude Code"`; scopes `[McpRead]`; `ExpiresAt`, `UserId` as given; `Workspaces` ids equal the input.
  - `Create_DuplicateWorkspaceIds_StoresEachOnce`: `[a, a, b]` → `Workspaces.Select(w => w.WorkspaceId)` equals `[a, b]`.
  - `Create_Invalid_Throws` (theory, `ArgumentException` family): empty user id; blank name; name of 101 chars; hash of 63 chars; uppercase hex hash; hash with a non-hex char; prefix not starting with `tops_`; prefix not 12 chars; no scopes; scope `"mcp:write"`; unknown scope `"admin"`; `allWorkspaces: false` with no ids; `allWorkspaces: true` with ids; `Guid.Empty` in ids; `expiresAt <= now`.
  - `IsActive_ReflectsExpiryAndRevocation`: true at `now`; false at `expiresAt` (boundary: expired when `now >= ExpiresAt`); false after `Revoke(now)`.
  - `Revoke_Twice_KeepsFirstTime`: `Revoke(t1)`, `Revoke(t2)` → `RevokedAt == t1`.
  - `RecordUse_WritesAtMostOncePerMinute`: first call → true, `LastUsedAt == t`; at `t + 30s` → false, unchanged; at `t + 60s` → true.
  - `AllowsWorkspace_SelectedVsAll`: selected `[a]` allows `a`, not `b`; all-workspaces allows any id.
  - `HasScope_OnlyGrantedScopes`: `[McpRead]` → `HasScope(McpRead)` true, `HasScope(McpLogs)` false.

- [ ] **Step 2: Run and see them fail**

Run: `cd backend && ~/.dotnet/dotnet test --project Tests/TimeOps.IntegrationTests -- --filter-class "*ApiTokenEntityTests"`
Expected: build error (types missing).

- [ ] **Step 3: Implement `ApiTokenScopes`, `ApiToken`, `ApiTokenWorkspace`** with the signatures above. Guards throw
  `ArgumentException` / `ArgumentOutOfRangeException` (messages are bug messages, allowed literals). Hash check: length
  64 and every char in `0-9a-f`. `RecordUse` writes only when `LastUsedAt is null || now - LastUsedAt >= LastUseWriteInterval`.
  `Revoke` / `RecordUse` do not touch `UpdatedBy` (no actor at authentication time). XML doc on the class: owner,
  installation-level, links the spec.

- [ ] **Step 4: Run and see them pass** (same command). Expected: all `ApiTokenEntityTests` PASS.

- [ ] **Step 5: Leave uncommitted** (no `git commit`).

---

### Task 2: Repository, EF configuration, migrations, docs

**Files:**
- Create: `backend/Src/TimeOps.Domains/Repositories/IApiTokenRepository.cs`
- Create: `backend/Src/TimeOps.Infra/Repos/ApiTokenRepository.cs`
- Create: `backend/Src/TimeOps.Infra/Configurations/ApiTokenConfiguration.cs` (`ApiTokenConfiguration` + `ApiTokenWorkspaceConfiguration`)
- Create: migrations `AddApiTokens` in `backend/Src/TimeOps.Migrations.Sqlite/Migrations/` and `backend/Src/TimeOps.Migrations.Postgres/Migrations/`
- Modify: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/WorkspaceTest/WorkspaceDeleteTests.cs` (a token selecting the deleted workspace)
- Modify: `docs/database.md` (ERD, tables `api_tokens`, `api_token_workspaces`, indexes; installation-level list at line ~29)
- Modify: `.claude/rules/database.md` (installation-level tables list: add `api_tokens`, `api_token_workspaces`)
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/ApiTokenTest/ApiTokenRepositoryTests.cs`

**Interfaces:**
- Consumes: Task 1 types.
- Produces (`IApiTokenRepository : IRepository<ApiToken>`, installation-level: no workspace id, like `IUserRepository`):
  - `Task<ApiToken?> FindByHashAsync(string tokenHash, CancellationToken ct)` — tracked (authentication records use).
  - `Task<ApiToken?> FindAsync(Guid tokenId, CancellationToken ct)` — tracked (admin revoke).
  - `Task<ApiToken?> FindForUserAsync(Guid userId, Guid tokenId, CancellationToken ct)` — tracked; null for another user's token.
  - `Task<IReadOnlyList<ApiToken>> ListForUserAsync(Guid userId, CancellationToken ct)` — no tracking, newest first (`CreatedAt` desc, then `Id`).
  - `Task<IReadOnlyList<ApiToken>> ListAllAsync(CancellationToken ct)` — no tracking, newest first (admin).
  - `Task<IReadOnlyList<ApiToken>> ListUnrevokedForUserAsync(Guid userId, CancellationToken ct)` — tracked (reset password revokes each).
  - `Task<int> CountActiveForUserAsync(Guid userId, DateTime now, CancellationToken ct)` — not revoked and `ExpiresAt > now`.
  - `Task<bool> NameExistsAsync(Guid userId, string name, DateTime now, CancellationToken ct)` — among active tokens only, exact match.
  - Workspaces auto-included on every read.

- [ ] **Step 1: Write the failing tests** (`ApiTokenRepositoryTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>`;
  each test creates its own user through `UserManager<User>` in a scope and its own workspaces with `TestWorkspace.CreateAsync`;
  writes in one scope, reads in a fresh scope, as `WorkspaceSecretRepositoryTests` does):
  - `Add_RoundTrips_AllColumnsUtc`: stored token read back by `FindByHashAsync` has the same name, prefix, scopes, `AllWorkspaces`, workspace ids, and `ExpiresAt.Kind`, `LastUsedAt.Kind`, `RevokedAt.Kind` (after `RecordUse` + `Revoke` + save) all `DateTimeKind.Utc`.
  - `Add_SameHashTwice_Throws`: second token with the same hash → `DbUpdateException`.
  - `FindForUser_OtherUsersToken_ReturnsNull`.
  - `ListForUser_NewestFirst_OnlyOwn`: three tokens for user A at increasing `now`, one for B → A's list is newest first, count 3.
  - `CountActive_IgnoresRevokedAndExpired`: active, revoked, expired (created with `expiresAt` just after `now`, counted at a later `now`) → 1.
  - `NameExists_ActiveOnly_ExactMatch`: active `"Claude Code"` → true for `"Claude Code"`, false for `"claude code"`; after revoking it → false; an expired one with name `"Old"` → false.
  - `ListUnrevokedForUser_ReturnsTrackedUnrevoked`: revoke each returned token, save, `CountActiveForUserAsync` → 0 and the other user's tokens untouched.
  - `DeleteUser_RemovesTokens`: `UserManager.DeleteAsync(user)` → `FindByHashAsync` null.
  - `DeleteWorkspace_RemovesLinkOnly`: token selecting `[ws1, ws2]`, delete `ws1` through the API (`DELETE` workspace route as `WorkspaceTests` does) → token still exists, `AllWorkspaces == false`, workspaces `[ws2]`.
  - In `WorkspaceDeleteTests.Delete_WithCredentialServerClusterAndApplications_RemovesEverything`: add a token selecting the deleted workspace before the delete; assert the delete succeeds (both providers) and the token has no workspaces after.

- [ ] **Step 2: Run and see them fail**

Run: `cd backend && ~/.dotnet/dotnet test --project Tests/TimeOps.IntegrationTests -- --filter-class "*ApiTokenRepositoryTests"`
Expected: build error (`IApiTokenRepository` missing).

- [ ] **Step 3: Implement `IApiTokenRepository` and `ApiTokenRepository`** (`public sealed class ApiTokenRepository(AppDbContext db) : Repository<ApiToken>(db), IApiTokenRepository`; registered by the Scrutor convention, nothing to add). Reads use `AsNoTracking()` except the `Find*` and `ListUnrevokedForUserAsync` methods.

- [ ] **Step 4: Implement `ApiTokenConfiguration` / `ApiTokenWorkspaceConfiguration`**:
  - `api_tokens`: `Id` `ValueGeneratedNever`; `Name` `HasMaxLength(NameMaxLength)`; `TokenHash` `HasMaxLength(TokenHashLength)`, **unique index** (`FindByHashAsync`); `DisplayPrefix` column `display_prefix`, `HasMaxLength(DisplayPrefixLength)`; scopes field → column `scopes`, `HasMaxLength(ScopesMaxLength)`; `Ignore(Scopes)`.
  - FK `UserId` → `User`, `OnDelete(Cascade)`; **index `(user_id, name)`** (FK, `ListForUserAsync`, `CountActiveForUserAsync`, `NameExistsAsync`). `ListAllAsync` scans (small table, admin only): no index, documented.
  - `Workspaces`: `HasMany(...).WithOne().HasForeignKey(w => w.TokenId).OnDelete(Cascade)`, field access, `AutoInclude()`.
  - `api_token_workspaces`: key `(TokenId, WorkspaceId)`; FK `WorkspaceId` → `Workspace` `OnDelete(Cascade)`; **index `workspace_id`** (FK; Postgres creates none).
  - Table name constants `TableName` on each configuration class.

- [ ] **Step 5: Add the migrations** (command in Global Constraints, name `AddApiTokens`, both providers). Inspect both:
  two tables, the unique hash index, `(user_id, name)` and `workspace_id` indexes, cascades on all three FKs, no
  unbounded string column, no unrelated table or key renamed.

- [ ] **Step 6: Run the new tests on SQLite** (Step 2 command, plus `--filter-class "*ApiTokenEntityTests"` and
  `--filter-class "*WorkspaceDeleteTests"`). Expected: all PASS.

- [ ] **Step 7: Run them on Postgres**

Run: `docker start time-postgres` then the same filters with `TIMEOPS_TEST_DB_PROVIDER=postgres` prefixed.
Expected: all PASS.

- [ ] **Step 8: Update docs**: `docs/database.md` ERD (`users ||--o{ api_tokens`, `api_tokens ||--o{ api_token_workspaces`, `workspaces ||--o{ api_token_workspaces`), a table section for each with columns as in the spec, each index with the query it serves, and `api_tokens` in the installation-level list; `.claude/rules/database.md` installation-level list.

- [ ] **Step 9: Full suite on SQLite** — `cd backend && ~/.dotnet/dotnet test --solution TimeOps.slnx`. Expected: no new failures (the known flaky `RunsHubTests.Subscribe_ReceivesEveryLineOnce_StepsAndFinalStatus` passes on re-run).

- [ ] **Step 10: Run `convention-reviewer`** on the change; fix findings. Leave uncommitted.
