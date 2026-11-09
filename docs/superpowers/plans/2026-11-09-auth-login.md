# Auth (login, first-run setup, roles) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every TimeOps request and page requires a signed-in user; a fresh install creates its first `system admin` on a setup page.

**Architecture:** ASP.NET Core Identity (`User`/`Role` in Domains, EF stores in Infra, `UserManager` used by Infra services). The Api adds cookie auth, a fallback "authenticated" policy and thin `/auth` endpoints that sign in a `ClaimsPrincipal` built by the service. React gets `/setup` and `/login` outside a guarded `_app` layout.

**Tech Stack:** .NET 10, ASP.NET Core Identity, EF Core (SQLite + Postgres), xunit v3; React 19, TanStack Router/Query, react-hook-form + zod, shadcn (Base UI).

**Spec:** `docs/superpowers/specs/2026-11-09-auth-login-design.md`

## Global Constraints

- `TimeOps.Domains` may reference `Microsoft.Extensions.Identity.Stores` and nothing ASP.NET.
- `TimeOps.Application` / `TimeOps.Infra` must not reference `Microsoft.AspNetCore.App`; `SignInManager`, cookies, `HttpContext` only in `TimeOps.Api`.
- Roles (stable values, never change once released): `dev`, `admin`, `system admin`, `user`.
- Password: Identity defaults + `RequiredLength = 8`. Lockout: 5 failed attempts → 5 minutes. Security stamp revalidation: 5 minutes. Persistent cookie ("remember me"): 14 days.
- Cookie: `HttpOnly`, `SameSite=Strict`, `SecurePolicy=SameAsRequest`; no redirects: 401/403 with the error envelope.
- Error codes: `AUTH_INVALID_CREDENTIALS` (401), `AUTH_LOCKED_OUT` (403), `AUTH_SETUP_COMPLETED` (409).
- No magic strings (constants), every string column has a max length, UTC `DateTime` for our own timestamps, migrations for both providers, docs updated in the same task as the change.
- Frontend: English only, theme tokens (`primary`, `card`, `background`, `muted-foreground`, `border`), no hard-coded hex colours.
- Backend commands run from `backend/` with `~/.dotnet/dotnet` if `dotnet` is missing.

## Review Focus

- Two `POST /auth/setup` at the same moment → exactly one 200, the other 409 `AUTH_SETUP_COMPLETED` (Task 3 test `Setup_Concurrent_OnlyOneSucceeds`).
- Login with different email casing / surrounding spaces (`" Admin@Example.com "`) → succeeds (Task 4 test `Login_EmailCaseAndSpaces_Succeeds`).
- `GET /openapi/v1.json` while anonymous in Development → 200, otherwise `pnpm gen:api` breaks under the fallback policy (Task 3 test `OpenApi_Anonymous_IsReachable`).
- `/login?redirect=//evil.com` or `https://evil.com` → after login lands on `/`, not off-site (Task 6 `safeRedirect`, manual check step).
- Cookie expires while a page is open → next API call's 401 sends the user to `/login?redirect=<page>` instead of showing an error toast (Task 6 manual check step).

---

### Task 1: Identity entities in Domains + convention docs

**Files:**
- Modify: `backend/Directory.Packages.props` (add `Microsoft.Extensions.Identity.Stores` 10.0.14, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.14)
- Modify: `backend/Src/TimeOps.Domains/TimeOps.Domains.csproj` (reference `Microsoft.Extensions.Identity.Stores`)
- Create: `backend/Src/TimeOps.Domains/Entities/User.cs`, `Role.cs`, `Roles.cs`
- Modify: `AGENTS.md`, `.claude/rules/backend.md`

**Interfaces:**
- Produces:
  - `public sealed class User : IdentityUser<Guid>` — `User(string email, DateTime now)` sets `Id = Guid.CreateVersion7()`, `UserName = Email = email`, `CreatedAt = now`, `SecurityStamp = Guid.NewGuid().ToString()`; private parameterless ctor for EF; `DateTime CreatedAt { get; private set; }`; constants `EmailMaxLength = 256`, `PasswordHashMaxLength = 512`, `StampMaxLength = 64`, `PhoneNumberMaxLength = 32`. Constructor throws `ArgumentException` for empty email or email longer than `EmailMaxLength`, and for `now.Kind != Utc`.
  - `public sealed class Role : IdentityRole<Guid>` — `Role(string name)` sets `Id = Guid.CreateVersion7()`, `Name = name`; `NameMaxLength = 64`.
  - `public static class Roles` — `Dev = "dev"`, `Admin = "admin"`, `SystemAdmin = "system admin"`, `User = "user"`, `IReadOnlyList<string> All`.

- [ ] **Step 1:** Add packages, entities and constants as above.
- [ ] **Step 2:** Verify no ASP.NET framework leaks: `dotnet list Src/TimeOps.Domains package --include-transitive | grep -i aspnetcore` → only no `Microsoft.AspNetCore.App` framework; `dotnet build TimeOps.slnx` → 0 errors.
- [ ] **Step 3:** Docs: `AGENTS.md` dependency rule ("Domains references only EfCore.Extensions **and `Microsoft.Extensions.Identity.Stores`**"), Domain conventions bullet "User/Role derive from Identity base classes, the documented exception to `AggregateRoot`", Decisions table row `Auth | ASP.NET Core Identity, cookie, login required on every host, first-run setup page, global roles | One login model for web and desktop`. `.claude/rules/backend.md` "Domain entities": the same exception; "Repositories": Identity entities are accessed through `UserManager<User>`/`RoleManager<Role>`, no `IUserRepository`.
- [ ] **Step 4:** Commit `feat(auth): add Identity user and role entities`.

### Task 2: Identity tables, migrations, role seeding

**Files:**
- Modify: `backend/Src/TimeOps.Infra/TimeOps.Infra.csproj` (+ `Microsoft.AspNetCore.Identity.EntityFrameworkCore`)
- Modify: `backend/Src/TimeOps.Infra/Contexts/AppDbContext.cs` → `IdentityDbContext<User, Role, Guid>, IDataProtectionKeyContext`; call `base.OnModelCreating` first.
- Create: `backend/Src/TimeOps.Infra/Configurations/UserConfiguration.cs`, `RoleConfiguration.cs`, `IdentityTablesConfiguration.cs` (user_roles, user_claims, user_logins, user_tokens, role_claims; table names + max lengths), constants `IdentityTables` for the 7 names.
- Create: `backend/Src/TimeOps.Application/Services/IRoleBootstrapService.cs`, `backend/Src/TimeOps.Infra/Services/Auth/RoleBootstrapService.cs`
- Create: `backend/Src/TimeOps.Infra/Extensions/IdentitySetup.cs`
- Modify: `backend/Src/TimeOps.Infra/Extensions/InfraSetup.cs` (`InitializeTimeOpsDatabaseAsync` calls role bootstrap after the workspace)
- Create: migrations `AddIdentity` in `TimeOps.Migrations.Sqlite` and `TimeOps.Migrations.Postgres`
- Modify: `docs/database.md`, `.claude/rules/database.md`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/AuthTest/RoleSeedTests.cs`

**Interfaces:**
- Produces:
  - `IdentitySetup.AddTimeOpsIdentity(this IServiceCollection services) : IdentityBuilder` — `AddIdentityCore<User>(o => { o.User.RequireUniqueEmail = true; o.Password.RequiredLength = 8; o.Lockout.MaxFailedAccessAttempts = 5; o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5); o.Lockout.AllowedForNewUsers = true; }).AddRoles<Role>().AddEntityFrameworkStores<AppDbContext>()`. Option values as named constants.
  - `IRoleBootstrapService.EnsureRolesAsync(CancellationToken ct) : Task` — creates each missing `Roles.All` entry via `RoleManager<Role>`; idempotent.
- Tables: `users`, `roles`, `user_roles`, `user_claims`, `user_logins`, `user_tokens`, `role_claims`. Every string column has `HasMaxLength` (entity constants for ours; 256 for claim types/values and login/token keys, 512 for token values). Identity's `LockoutEnd` stays `DateTimeOffset?` (Identity's type; documented exception to the UTC `DateTime` rule; never queried or sorted).

- [ ] **Step 1: Write the failing test** `RoleSeedTests.Startup_SeedsFourRoles_Idempotent`: start factory, resolve `RoleManager<Role>` in a scope, assert `Roles.All` each `RoleExistsAsync == true` and `roles.Count() == 4`; call `services.InitializeTimeOpsDatabaseAsync()` again, count still 4.
- [ ] **Step 2:** Run `dotnet test --solution TimeOps.slnx --filter-class "*RoleSeedTests"` → FAIL (does not compile / no roles).
- [ ] **Step 3:** Implement context, configurations, `IdentitySetup`, bootstrap. Api `Program.cs`: call `builder.Services.AddTimeOpsIdentity();` (Task 3 extends the returned builder).
- [ ] **Step 4:** Add migrations twice: `dotnet ef migrations add AddIdentity --project Src/TimeOps.Migrations.Sqlite -- sqlite` and the same for Postgres (use the design-time factories' argument convention). Inspect: table names snake_case without `asp_net_`, no unbounded string columns.
- [ ] **Step 5:** Run the test on SQLite, then `TIMEOPS_TEST_DB_PROVIDER=postgres` if a Postgres server is configured → PASS. Existing workspace tests still PASS (no auth yet).
- [ ] **Step 6:** Docs: `docs/database.md` ERD + tables + indexes (`normalized_user_name` unique → login lookup, `normalized_email` → email lookup, `user_roles.role_id` → roles of a user); `.claude/rules/database.md`: users/roles are installation-level (no `workspace_id`), like `data_protection_keys`; `LockoutEnd` exception.
- [ ] **Step 7:** Commit `feat(auth): add Identity tables and seed roles`.

### Task 3: Cookie auth, fallback policy, first-run setup, `me`

**Files:**
- Create: `backend/Src/TimeOps.Contracts/Auth/AuthContracts.cs`
- Create: `backend/Src/TimeOps.Application/Features/Auth/` — `ISetupService.cs`, `IAuthService.cs`, `AuthErrors.cs`, `AuthMappings.cs`, `SignInGrant.cs`, `Validators/SetupRequestValidator.cs`
- Create: `backend/Src/TimeOps.Infra/Services/Auth/SetupService.cs`, `AuthService.cs`, `SetupLock.cs`
- Create: `backend/Src/TimeOps.Api/Configs/AuthConfig.cs`, `backend/Src/TimeOps.Api/Endpoints/AuthEndpoints.cs`
- Modify: `backend/Src/TimeOps.Api/Program.cs` (auth registration, `UseAuthentication`/`UseAuthorization` after error handling, `MapOpenApi(...).AllowAnonymous()`)
- Modify: `backend/Tests/TimeOps.IntegrationTests/Infrastructure/TimeOpsApiFactory.cs`, `TestWorkspace.cs`
- Create: `docs/api/auth.md`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/AuthTest/SetupTests.cs`, `AnonymousAccessTests.cs`

**Interfaces:**
- Consumes: `User`, `Roles`, `AddTimeOpsIdentity()` (Tasks 1–2).
- Produces:
  - Contracts: `record SetupStatusResponse(bool NeedsSetup)`, `record SetupRequest(string Email, string Password)`, `record LoginRequest(string Email, string Password, bool RememberMe)`, `record CurrentUserResponse(Guid Id, string Email, IReadOnlyList<string> Roles, DateTime CreatedAt)`.
  - Application: `sealed record SignInGrant(ClaimsPrincipal Principal, bool IsPersistent, CurrentUserResponse User)`.
  - `ISetupService.GetStatusAsync(CancellationToken ct) : Task<SetupStatusResponse>`; `ISetupService.CompleteAsync(SetupRequest request, CancellationToken ct) : Task<Result<SignInGrant>>` (IsPersistent = false).
  - `IAuthService.GetCurrentUserAsync(Guid userId, CancellationToken ct) : Task<Result<CurrentUserResponse>>`.
  - `AuthErrors.Codes`: `InvalidCredentials = "AUTH_INVALID_CREDENTIALS"`, `LockedOut = "AUTH_LOCKED_OUT"`, `SetupCompleted = "AUTH_SETUP_COMPLETED"`; factories `InvalidCredentials` (401 via `AppError.WithStatus`), `LockedOut` (403), `SetupCompleted` (409), `PasswordRejected(IEnumerable<IdentityError>)` → validation-shaped 400 with `details.password`.
  - `SetupLock`: singleton wrapping `SemaphoreSlim(1, 1)`; registered explicitly as singleton (not by the `*Service` convention).
  - `AuthConfig.AddTimeOpsAuth(this IServiceCollection, IdentityBuilder)`: `.AddSignInManager()`, `AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies()`, cookie options from Global Constraints (cookie name constant `CookieName = "timeops.auth"`, `ExpireTimeSpan = 14 days`, `SlidingExpiration = true`), `OnRedirectToLogin` → status 401, `OnRedirectToAccessDenied` → 403, `SecurityStampValidatorOptions.ValidationInterval = 5 min`, `FallbackPolicy = RequireAuthenticatedUser`, `Policies.SystemAdmin = "SystemAdmin"` → `RequireRole(Roles.SystemAdmin)`.
  - `AuthEndpoints` group `/auth`, tag `Auth`, routes `Setup = "/setup"`, `Login = "/login"`, `Logout = "/logout"`, `Me = "/me"`; operations `GetSetupStatus`, `CompleteSetup`, `Login`, `Logout`, `GetCurrentUser`. Setup endpoints `.AllowAnonymous()`; on success `http.SignInAsync(IdentityConstants.ApplicationScheme, grant.Principal, new AuthenticationProperties { IsPersistent = grant.IsPersistent })` then `ApiResults.Ok(http, grant.User)`. `me` reads the user id from `ClaimTypes.NameIdentifier`.
  - Test infra: `TimeOpsApiFactory.AdminEmail = "admin@timeops.test"`, `AdminPassword = "Test-Passw0rd!"`; `Task<HttpClient> CreateSignedInClientAsync()` — first call completes setup (guarded by a per-factory `SemaphoreSlim`) and caches the auth cookie; every call returns a new client with that cookie attached. `TestWorkspace.CreateAsync` defaults to `await api.CreateSignedInClientAsync()`.

- [ ] **Step 1: Write the failing tests** (`SetupTests`, each with its own `await using var api = new TimeOpsApiFactory();` because "no users" is global state):
  - `Status_EmptyDatabase_NeedsSetup` → `GET /api/v1/auth/setup` anonymous → `NeedsSetup == true`.
  - `Complete_Valid_CreatesSystemAdminAndSignsIn` → 200, `User.Roles == [Roles.SystemAdmin]`, response sets cookie `timeops.auth`; `GET /auth/me` with that client → same email; status now `NeedsSetup == false`.
  - `Complete_Twice_ReturnsConflict` → second → `ApiAssert.Error(response, 409, AuthErrors.Codes.SetupCompleted)`.
  - `Complete_ShortPassword_ReturnsValidation` (`"Ab1!"`) and `Complete_InvalidEmail_ReturnsValidation` (`"not-an-email"`) → 400 `VALIDATION_FAILED`, `details` has `password` / `email`.
  - `Setup_Concurrent_OnlyOneSucceeds` → two `Task.WhenAll` POSTs with different emails → statuses `{200, 409}`.
  - `AnonymousAccessTests.Workspaces_Anonymous_ReturnsUnauthorized` → `GET /api/v1/workspaces` → `ApiAssert.Error(response, 401, CommonErrors.Codes.Unauthorized)`. Add `CommonErrors.Codes.Unauthorized = "UNAUTHORIZED"` and `Forbidden = "FORBIDDEN"`, mapped in `CodeForStatus` for 401 / 403.
  - `AnonymousAccessTests.Me_Anonymous_ReturnsUnauthorized`, `OpenApi_Anonymous_IsReachable` (`GET /openapi/v1.json` → 200).
- [ ] **Step 2:** Run `dotnet test --solution TimeOps.slnx` → new tests FAIL.
- [ ] **Step 3:** Implement contracts, services, errors, `AuthConfig`, endpoints, `Program.cs` wiring. `CompleteAsync`: validate → `await setupLock.WaitAsync` → if `userManager.Users.AnyAsync()` return `SetupCompleted` → `CreateAsync(user, password)` (map Identity errors with `PasswordRejected`) → `AddToRoleAsync(user, Roles.SystemAdmin)` → principal from `IUserClaimsPrincipalFactory<User>`. Email trimmed before use.
- [ ] **Step 4:** Update `TimeOpsApiFactory` / `TestWorkspace`; run the full suite → all PASS (existing workspace tests now signed in).
- [ ] **Step 5:** `docs/api/auth.md`: the five endpoints (Task 4's included as "Task 4"), each error code with status and endpoint. `.claude/rules/testing.md`: signed-in client helper, setup tests need their own factory.
- [ ] **Step 6:** Commit `feat(auth): cookie auth, first-run setup and current user`.

### Task 4: Login, logout, lockout

**Files:**
- Create: `backend/Src/TimeOps.Application/Features/Auth/Validators/LoginRequestValidator.cs`
- Modify: `IAuthService.cs`, `AuthService.cs`, `AuthEndpoints.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/AuthTest/LoginTests.cs`

**Interfaces:**
- Consumes: Task 3's `SignInGrant`, `AuthErrors`, endpoints group.
- Produces: `IAuthService.LoginAsync(LoginRequest request, CancellationToken ct) : Task<Result<SignInGrant>>`. Logout endpoint: `http.SignOutAsync(IdentityConstants.ApplicationScheme)` → 204.

- [ ] **Step 1: Write the failing tests** (one factory per test class is fine; lockout tests create their own user via setup in their own factory):
  - `Login_Valid_ReturnsUserAndCookie` → 200, roles contain `system admin`; `me` → 200.
  - `Login_WrongPassword_ReturnsInvalidCredentials` → 401 `AUTH_INVALID_CREDENTIALS`.
  - `Login_UnknownEmail_ReturnsSameError` → 401 `AUTH_INVALID_CREDENTIALS`, same `message` as wrong password.
  - `Login_EmailCaseAndSpaces_Succeeds` → `" ADMIN@timeops.TEST "` → 200.
  - `Login_FiveFailures_LocksOut` → 5 wrong → each 401; 6th with the **correct** password → 403 `AUTH_LOCKED_OUT`.
  - `Login_RememberMe_SetsPersistentCookie` → `Set-Cookie` has `expires=`; without it → no `expires`.
  - `Logout_ThenMe_ReturnsUnauthorized` → 204, then `me` 401.
  - `Login_EmptyBody_ReturnsValidation` → 400 `VALIDATION_FAILED`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implement `LoginAsync`: validate → trim → `FindByEmailAsync` (null → `InvalidCredentials`) → `IsLockedOutAsync` → `LockedOut` → `CheckPasswordAsync`; false → `AccessFailedAsync`, then `IsLockedOutAsync` ? `LockedOut` : `InvalidCredentials`; true → `ResetAccessFailedCountAsync`, build principal, `IsPersistent = request.RememberMe`. Never log the password or email+password together.
- [ ] **Step 4:** Run full suite on SQLite (and Postgres if available) → PASS.
- [ ] **Step 5:** Commit `feat(auth): login, logout and lockout`.

### Task 5: Frontend auth service, route guard, 401 handling

**Files:**
- Create: `frontend/src/services/api/auth-service.ts`, `frontend/src/mocks/services/auth-service.ts`, `frontend/src/hooks/api/use-auth.ts`, `frontend/src/lib/redirect.ts`
- Create: `frontend/src/routes/_app.tsx`; move `routes/index.tsx`, `settings.tsx`, `clusters/`, `runs/`, `servers/` under `routes/_app/` (URLs unchanged); regenerate `routeTree.gen.ts`
- Modify: `frontend/src/routes/__root.tsx` (only `<Outlet />` + devtools), `frontend/src/lib/api.ts` (drop bearer interceptor, add 401 interceptor), `frontend/src/store/session.ts` (remove `apiToken`; delete file if empty and fix imports, including `lib/signalr.ts` `accessTokenFactory`), `frontend/src/main.tsx` (wire router into the interceptor)
- Modify: `frontend/src/@types/api.gen.ts` (`pnpm gen:api` against the running Api)
- Modify: `.claude/rules/frontend.md` "Auth", `docs/roadmap.md` §0.3 auth line

**Interfaces:**
- Consumes: Task 3/4 endpoints; generated types `components["schemas"]["CurrentUserResponse"]`, `SetupStatusResponse`, `SetupRequest`, `LoginRequest`.
- Produces:
  - `authService`: `getSetupStatus(): Promise<SetupStatusResponse>`, `completeSetup(req: SetupRequest): Promise<CurrentUserResponse>`, `login(req: LoginRequest): Promise<CurrentUserResponse>`, `logout(): Promise<void>`, `getMe(): Promise<CurrentUserResponse>`; base URL `/v1/auth`. Mock: setup done, any credentials → mock user `{ email: "admin@timeops.local", roles: ["system admin"] }`.
  - `AUTH_QUERY_KEYS = { UseGetSetupStatus: () => ["UseGetSetupStatus"], UseGetMe: () => ["UseGetMe"] }`; hooks `useGetMe()`, `useLogin()`, `useCompleteSetup()`, `useLogout()` (login/setup `onSuccess` → `setQueryData(UseGetMe, user)` and setup status `{ needsSetup: false }`; logout `onSuccess` → `queryClient.clear()`; login/setup mutations `meta: { skipErrorToast: true }` because the page shows the error).
  - `safeRedirect(value: unknown): string` — returns `value` only if it is a string starting with `/` and not `//` or `/\`; otherwise `"/"`.
  - `_app.tsx` `beforeLoad({ context, location })`: `ensureQueryData(setup)` → `needsSetup` ⇒ `throw redirect({ to: "/setup" })`; `ensureQueryData(me)` rejects with axios 401 ⇒ `throw redirect({ to: "/login", search: { redirect: location.href } })`; other errors rethrow. Component renders `<AppShell><Outlet /></AppShell>`.
  - axios interceptor: response 401 for a URL not starting with `/v1/auth/` ⇒ `queryClient.clear()` and `router.navigate({ to: "/login", search: { redirect: current href } })`; still rejects the promise.

- [ ] **Step 1:** Implement service, mock, hooks, `safeRedirect`, route move, `_app.tsx`, interceptor, session cleanup.
- [ ] **Step 2:** `cd frontend && pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"` → all pass.
- [ ] **Step 3: Manual check** (Api running on a fresh SQLite file, `VITE_USE_MOCKS=false`, `pnpm dev`): open `/servers` → redirected to `/setup` (page may be a placeholder until Task 6); after setup via curl, open `/servers` in a new browser profile → `/login?redirect=%2Fservers`.
- [ ] **Step 4:** Docs: `.claude/rules/frontend.md` "Auth": cookie auth on every host, `_app` guard, 401 interceptor, no bearer token. `docs/roadmap.md` §0.3: "Auth: same-origin cookie auth (ASP.NET Core Identity) on every host, login required; first run shows a setup page that creates the first system admin. CSRF: `SameSite=Strict` cookie. No external auth server."
- [ ] **Step 5:** Commit `feat(frontend): auth service, route guard and 401 handling`.

### Task 6: Login and setup pages, logout

**Files:**
- Create: `frontend/src/components/auth/auth-layout.tsx` (top bar, centred card with glow, footer), `frontend/src/routes/login.tsx`, `frontend/src/routes/setup.tsx`
- Modify: `frontend/src/components/layout/app-header.tsx` (user menu: email, roles, "Sign out")
- Add shadcn components if missing: `checkbox`, `label`, `field`/`form` (`pnpm dlx shadcn@latest add <name>`)

**Interfaces:**
- Consumes: Task 5 hooks, `safeRedirect`.
- Produces: `AuthLayout({ children })`; routes `/login` (search `{ redirect?: string }`, `beforeLoad`: if `me` resolves ⇒ redirect to `/`; if setup needed ⇒ `/setup`) and `/setup` (`beforeLoad`: setup done ⇒ `/login`).

Port of `/Users/dev/Downloads/kubelens---kubernetes-multi-cluster-dashboard-&-ide/src/components/auth/LoginPage.tsx`, element for element, English copy, theme tokens:

| Mockup element | TimeOps |
|---|---|
| Top bar: "T" logo tile + "TimeOps" | same; tile `bg-primary text-primary-foreground` |
| Pill with pulsing dot "Infrastructure Gateway v2.4" | pill "Infrastructure gateway", dot `bg-success` pulsing, no version |
| Card with two blurred glows | same; glows `bg-primary/10` |
| Key icon tile, title, subtitle | `KeyRound` in `bg-primary/15 text-primary`; "Sign in to TimeOps"; "Manage servers, Kubernetes clusters and access." |
| Error box | `border-destructive/30 bg-destructive/10 text-destructive`; text = API `error.message` |
| Email with `Mail` icon, password with `Lock` + show/hide | same; labels "Email", "Password" |
| "Forgot password?" link | plain hint under the password: "Forgot your password? Ask a system admin." |
| Remember me checkbox | "Keep me signed in" → `rememberMe` |
| "MFA 2-Factor" badge | removed |
| Button with `ArrowRight`, loading text | "Sign in" / "Signing in…" |
| Quick demo accounts | removed |
| Footer copyright + claims | "TimeOps · self-hosted" left; nothing else |
| Pre-filled credentials | removed (empty fields, email `autoFocus`) |

Setup page in the same layout: icon `ShieldCheck`, title "Create the admin account", subtitle "This account becomes the first system admin.", fields Email, Password, Confirm password (zod: valid email; password ≥ 8; confirm equals password, message "Passwords do not match."), button "Create account" / "Creating…". On success navigate to `/`. On 409 `AUTH_SETUP_COMPLETED` navigate to `/login`.

- [ ] **Step 1:** Implement layout, pages, header user menu (Base UI dropdown, `render` prop, "Sign out" → `useLogout` → navigate `/login`).
- [ ] **Step 2:** `pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"` → pass.
- [ ] **Step 3: Manual check** against the real Api on a fresh database: `/` → `/setup` → create admin → overview loads; sign out → `/login`; wrong password shows "invalid" error box; `/login?redirect=%2Fruns` → after sign in lands on `/runs`; `/login?redirect=%2F%2Fevil.com` → lands on `/`; delete the cookie in devtools, click a nav item → back on `/login?redirect=...` with no error toast; 6 wrong attempts → locked message. Compare side by side with the mockup screenshot (only the listed removals differ).
- [ ] **Step 4:** Commit `feat(frontend): login and setup pages, sign out`.

### Task 7: Convention review

- [ ] **Step 1:** Run the `convention-reviewer` subagent on the branch diff; fix findings.
- [ ] **Step 2:** Full checks: `cd backend && dotnet build TimeOps.slnx && dotnet test --solution TimeOps.slnx` (+ Postgres if available); `cd frontend && pnpm lint && pnpm typecheck && pnpm build` → all green.
- [ ] **Step 3:** Commit fixes `chore(auth): convention review fixes`.
