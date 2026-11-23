# Auth: login, first-run setup, roles

Date: 2026-11-09. Status: approved.

## Intent

TimeOps holds SSH keys and drives servers, so nobody may use it without signing in. Every host (web, desktop) shows
a login page until the user is authenticated. A fresh install has no users: the first visitor creates the first
`system admin` on a setup page, like Grafana/Gitea/Portainer. Roles exist from day one so later features can use
them, but fine-grained RBAC is explicitly postponed.

## Goals (this round)

- Backend: ASP.NET Core Identity with cookie auth; every endpoint requires a signed-in user by default.
- First-run setup: `GET /auth/setup` tells whether setup is needed; `POST /auth/setup` creates the first user with
  role `system admin` and signs them in. Works only while the users table is empty.
- Login, logout, `me` (current user + roles).
- Four fixed roles seeded at startup: `dev`, `admin`, `system admin`, `user`. A user has many roles. Roles are
  global (installation-wide), not per workspace.
- Frontend: `/setup` and `/login` pages, route guard, redirect back after login, global 401 handling, logout in the
  user menu.

## Non-goals (this round)

- RBAC / per-role permissions. Only one policy exists (`SystemAdmin`) for the next round's user management.
- User management (list, create, edit roles, lock, delete, reset password), backend and frontend. Next round.
- Change own password. Next round, together with user management.
- Forgot password by email (no SMTP; a system admin resets passwords, next round). A host command
  `TimeOps.Api reset-password` exists since 2026-11-23 for a user who cannot sign in (docs/api/auth.md).
- MFA, external login providers, per-workspace roles, setup token.
- Seeding an admin from configuration. Can be added later for automated deploys.

## Anti-goals

- A known default password, or any account that exists before the person installing it creates it.
- Endpoints that are open because someone forgot an attribute (fallback policy prevents this).
- Secrets (passwords, hashes, cookies) in logs or responses.
- Breaking `Application`/`Infra` "no ASP.NET" rule: the CLI must still be able to host them.

## Decisions agreed with the user

| Topic | Decision |
|---|---|
| Identity | ASP.NET Core Identity's built-in users/roles/user-roles |
| Entity location | `User : IdentityUser<Guid>` and `Role : IdentityRole<Guid>` live in **`TimeOps.Domains`**. Docs change to allow `Microsoft.Extensions.Identity.Stores` there (not ASP.NET) |
| Roles | Hard-coded list, seeded idempotently: `dev`, `admin`, `system admin`, `user`. Many roles per user. Global |
| First user | Setup page on first run, no seed, no setup token (risk accepted: the first visitor of a fresh install becomes admin) |
| Last admin | The last `system admin` can never be deleted or lose the role (enforced when user management lands) |
| Checking access | Fallback policy = authenticated; named policies, role → policy mapping in one file; API answers 401/403, never redirects |
| Session revocation | Security stamp revalidated every 5 minutes |
| Password | Identity defaults with `RequiredLength = 8`; lockout after 5 failed attempts for 5 minutes |
| Frontend scope | Login (+ setup, guard, logout) only; user management UI later. Login page ported from the reference KubeLens mockup |

## Backend design

### Packages

- `TimeOps.Domains`: `Microsoft.Extensions.Identity.Stores` (holds `IdentityUser<TKey>`, `IdentityRole<TKey>`; no
  ASP.NET framework reference).
- `TimeOps.Infra`: `Microsoft.AspNetCore.Identity.EntityFrameworkCore` (EF stores; depends on
  `Microsoft.Extensions.Identity.Stores` + EF Core only, no `Microsoft.AspNetCore.App`). Verify after restore that
  no framework reference leaks in (`dotnet list package --include-transitive`).
- `TimeOps.Api`: nothing new (`SignInManager`, cookies and authorization ship with `Microsoft.AspNetCore.App`).

### Domain

- `TimeOps.Domains/Entities/User.cs`: `sealed class User : IdentityUser<Guid>`. Documented exception to "derive from
  `AggregateRoot`" (single inheritance). Still: `Id = Guid.CreateVersion7()`, `CreatedAt` (UTC, from
  `TimeProvider` passed into the constructor), `EmailMaxLength` etc. constants, a constructor taking email + now
  that sets `UserName = Email = email`.
- `TimeOps.Domains/Entities/Role.cs`: `sealed class Role : IdentityRole<Guid>`, `Id = Guid.CreateVersion7()`.
- `TimeOps.Domains/Entities/Roles.cs` (or constants on `Role`): `Dev = "dev"`, `Admin = "admin"`,
  `SystemAdmin = "system admin"`, `User = "user"`, and `All` (the list to seed). Exact string values are the
  builder's call but must never change once released (they are stored and later sent to the frontend).
- Users and roles are **installation-level**, no `workspace_id` (same category as `data_protection_keys`).
  Document this exception in `.claude/rules/database.md` and `docs/database.md`.

### Data

- `AppDbContext : IdentityDbContext<User, Role, Guid>`; keep `IDataProtectionKeyContext`. `OnModelCreating` must call
  `base.OnModelCreating` before `ApplyConfigurationsFromAssembly`.
- Table names: `users`, `roles`, `user_roles`, `user_claims`, `user_logins`, `user_tokens`, `role_claims`
  (snake_case convention would otherwise produce `asp_net_users`).
- Every string column gets a max length (rule): Identity sets 256 on names/emails; add lengths for `password_hash`,
  `security_stamp`, `concurrency_stamp`, `phone_number`, claim/login/token columns. Constants on the entities
  where they are ours; builder chooses values.
- Unique index on `normalized_user_name` and `normalized_email` (Identity defaults) works on both providers.
- Migrations for both providers (`AddIdentity`). Update `docs/database.md` ERD + index table.
- Startup (`InitializeTimeOpsDatabaseAsync`): after migrations, create missing roles from `Roles.All`; idempotent.

### Registration

- Infra: `AddTimeOpsIdentity()` →
  `services.AddIdentityCore<User>(options).AddRoles<Role>().AddEntityFrameworkStores<AppDbContext>()`, options:
  unique email, `RequiredLength = 8`, lockout 5 attempts / 5 minutes, `Lockout.AllowedForNewUsers = true`.
  Returns the `IdentityBuilder` so the Api can add the sign-in manager.
- Api: `.AddSignInManager()`; `AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies()`;
  cookie: `HttpOnly`, `SameSite=Strict`, `SecurePolicy=SameAsRequest` (desktop/dev run on http), name constant,
  `OnRedirectToLogin` → 401 and `OnRedirectToAccessDenied` → 403 (no redirect; the existing status-code handler
  wraps them in the error envelope). Sliding expiration; persistent cookie (14 days) only when "Remember me".
- `SecurityStampValidatorOptions.ValidationInterval = 5 minutes`.
- Authorization: `FallbackPolicy = RequireAuthenticatedUser()`; `Policies.SystemAdmin` (role `system admin`).
  `Policies` constants + the role → policy mapping live in one Api file (`Configs/AuthConfig.cs`).
- CSRF: `SameSite=Strict` on the auth cookie, plus `SameOriginGuard`: unsafe methods carrying a `Sec-Fetch-Site`
  other than `same-origin`/`none` get 403 (SameSite ignores ports and sub-domains, so `localhost:<other port>` or a
  deployed app on a sibling sub-domain would otherwise be trusted).

### Application / Infra

- `TimeOps.Application/Features/Auth/`: `IAuthService`, `ISetupService`, validators, `AuthErrors`, mappings.
- `TimeOps.Infra/Services/Auth/`: implementations using `UserManager<User>` / `RoleManager<Role>` (Identity's
  store abstractions; they count as the data port for these entities, so no `IUserRepository` is needed and services
  still never touch `AppDbContext`).
- `ISetupService.GetStatusAsync` → `SetupStatusResponse(bool NeedsSetup)` (true when no user exists).
- `ISetupService.CompleteAsync(SetupRequest(Email, Password))` → validates, takes a process-wide lock (singleton
  `SemaphoreSlim`; SQLite = single instance), re-checks "no users", creates the user, adds role `system admin`.
  Returns `AUTH_SETUP_COMPLETED` (409) when a user already exists. Returns a principal for sign-in (below).
- `IAuthService.LoginAsync(LoginRequest(Email, Password, RememberMe))` → finds by email, checks lockout, checks
  password with `UserManager` (`AccessFailedAsync` / `ResetAccessFailedCountAsync`). Errors:
  `AUTH_INVALID_CREDENTIALS` (401, same message for unknown email and wrong password), `AUTH_LOCKED_OUT` (403).
- Both return an Application type (not in Contracts) carrying the `ClaimsPrincipal` built by
  `IUserClaimsPrincipalFactory<User>` (Identity core, not ASP.NET) plus `RememberMe`. The endpoint only calls
  `HttpContext.SignInAsync(IdentityConstants.ApplicationScheme, principal, properties)`.
- `IAuthService.GetCurrentUserAsync(Guid userId)` → `CurrentUserResponse(Guid Id, string Email, IReadOnlyList<string>
  Roles, DateTime CreatedAt)`.
- Identity password errors map to a validation-style `AppError` with `details.password`.

### Endpoints (`AuthEndpoints`, group `/auth`, tag `Auth`)

| Method | Route | Auth | Result |
|---|---|---|---|
| GET | `/auth/setup` | anonymous | `SetupStatusResponse` |
| POST | `/auth/setup` | anonymous | 200 `CurrentUserResponse` + cookie; 400; 409 `AUTH_SETUP_COMPLETED` |
| POST | `/auth/login` | anonymous | 200 `CurrentUserResponse` + cookie; 400; 401 `AUTH_INVALID_CREDENTIALS`; 403 `AUTH_LOCKED_OUT` |
| POST | `/auth/logout` | signed in | 204, cookie removed |
| GET | `/auth/me` | signed in | `CurrentUserResponse`; 401 when anonymous |

Operation names as constants (`GetSetupStatus`, `CompleteSetup`, `Login`, `Logout`, `GetCurrentUser`). Everything
else (workspaces, ...) now requires sign-in through the fallback policy. Error codes documented in `docs/api/auth.md`
(create `docs/api/`).

### Tests (integration, both providers)

- Factory helper: `api.CreateSignedInClientAsync()` — completes setup once per factory (first call), otherwise logs
  in with the factory's admin credentials; the test client keeps cookies. `TestWorkspace.CreateAsync` uses it, so
  existing workspace tests keep passing.
- Setup: status true on empty DB; complete → 200 + user has `system admin` + `me` works; second setup → 409; weak
  password / bad email → 400. These need their own factory (global state: "no users").
- Login: success; wrong password → 401; unknown email → 401 with the same code; 5 failures → 403 locked
  (fake `TimeProvider` if needed, no sleeps); logout → `me` returns 401.
- Anonymous call to `/workspaces` → 401 with the envelope.
- Roles seeded idempotently (start twice → still 4 roles).

## Frontend design

- `src/services/api/auth-service.ts` (+ mock in `src/mocks/services/auth-service.ts`: setup done, any credentials
  sign in as a mock `system admin`) and `src/hooks/api/use-auth.ts` (`QUERY_KEYS.auth.me`, `.setup`).
- Types from `pnpm gen:api` once the endpoints exist.
- Routes: `__root.tsx` renders only `<Outlet />` (+ devtools). New pathless layout `_app.tsx` renders `AppShell` and
  guards in `beforeLoad`: `ensureQueryData(setup)` → `needsSetup` ⇒ redirect `/setup`; `ensureQueryData(me)` → 401 ⇒
  redirect `/login?redirect=<current href>`. Existing pages move under `routes/_app/` (URLs unchanged).
- `/login` and `/setup` live outside `_app` (no shell). `/login` redirects to `/` when already signed in; `/setup`
  redirects to `/login` when setup is done. After login: navigate to `redirect` if it is a same-origin relative path,
  else `/`.
- axios response interceptor: 401 on any request except `/auth/*` ⇒ clear the query cache and go to
  `/login?redirect=...`.
- Logout item in the header user menu: `POST /auth/logout`, clear cache, go to `/login`.
- Remove the per-launch `apiToken` from `store/session.ts` and the bearer interceptor (cookie auth everywhere now).
- Forms: react-hook-form + zod, shadcn components.

### Login page port (reference: `kubelens.../src/components/auth/LoginPage.tsx`)

Port the layout element by element (top bar with logo + status pill, centred card with glow, key icon, title,
subtitle, error box, email field with icon, password field with icon + show/hide, remember-me row, primary button
with arrow, footer bar), in English. Colors come from the app's theme tokens (`bg-background`, `bg-card`,
`border`, `text-muted-foreground`, `primary` for the logo, icon tile, glow, focus ring and button), not the
mockup's hard-coded hex/`blue-600`, so the page stays consistent with the rest of the app. Elements removed on purpose because they would be false in TimeOps:

- "Quick demo login" accounts (fake users, hard-coded password).
- "Forgot password?" link (no email reset; replaced by the hint "Forgot your password? Ask a system admin.").
- "MFA 2-Factor" badge (no MFA).
- Version "v2.4" in the pill, and the footer claims ("© TimeOps Infrastructure Inc.", "Security Audit Certified").
- Pre-filled email/password.

`/setup` reuses the same shell and card: title "Create the admin account", email, password, confirm password,
button "Create account".

## Docs to update in the same change

- `AGENTS.md`: Domains may reference `Microsoft.Extensions.Identity.Stores`; Decisions table gets an "Auth" row;
  User/Role exception to `AggregateRoot`.
- `.claude/rules/backend.md` (entity exception, `UserManager` as data port for Identity entities),
  `.claude/rules/database.md` (installation-level tables), `.claude/rules/frontend.md` "Auth" section,
  `.claude/rules/testing.md` (signed-in client helper).
- `docs/roadmap.md` §0.3 auth line: login everywhere, no per-launch token.
- `docs/database.md`: Identity tables, indexes.
- `docs/api/auth.md`: endpoints and error codes.

## Left to the builder

- Exact column max lengths, cookie name, role string values (lowercase, stable).
- File/class names inside the agreed folders.
- Whether `ISetupService` and `IAuthService` are one service or two (keep them small).
