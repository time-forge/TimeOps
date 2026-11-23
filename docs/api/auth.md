# Auth API

Cookie authentication (ASP.NET Core Identity). Every `/api/v1` endpoint requires a signed-in user unless marked
**anonymous** below. The session cookie `timeops.auth` is `HttpOnly` and `SameSite=Strict`; the frontend sends it
automatically (same origin). Responses use the standard envelope (`.claude/rules/backend.md` "Errors").

## Endpoints

| Method | Route | Auth | Success | Errors |
|---|---|---|---|---|
| GET | `/api/v1/auth/setup` | anonymous | `200 { needsSetup }` — true while no user exists | |
| POST | `/api/v1/auth/setup` | anonymous | `200 CurrentUserResponse` + cookie; the user gets role `system admin` | 400 `VALIDATION_FAILED`, 409 `AUTH_SETUP_COMPLETED` |
| POST | `/api/v1/auth/login` | anonymous | `200 CurrentUserResponse` + cookie (persistent 14 days when `rememberMe`) | 400 `VALIDATION_FAILED`, 401 `AUTH_INVALID_CREDENTIALS`, 403 `AUTH_LOCKED_OUT` |
| POST | `/api/v1/auth/logout` | anonymous | `204`, cookie removed (also when the session already expired); with a valid session, the user's open terminals are closed first (`signed_out`, `docs/api/terminal.md`) | |
| GET | `/api/v1/auth/me` | signed in | `200 CurrentUserResponse` | 401 `UNAUTHORIZED`, 401 `AUTH_SESSION_EXPIRED` |

`CurrentUserResponse`: `{ id, email, roles: string[], createdAt }`. Roles are the fixed names `dev`, `admin`,
`system admin`, `user`.

## Password reset (host command, no endpoint)

A user who cannot sign in (forgotten password, the only admin locked out) is reset on the machine or container that runs
the Api, with the Api's own configuration and database. No HTTP endpoint exists: access to the host is the authorization.

```bash
TimeOps.Api reset-password --email <email>                       # asks twice, without echo
TimeOps.Api reset-password --email <email> --password-stdin      # scripts, `docker exec -i`
TimeOps.Api reset-password --email <email> --password-file <path> # a mounted Kubernetes Secret (distroless images)
dotnet run --project Src/TimeOps.Api -- reset-password --email <email>   # development
```

It applies Identity's password rules, clears the lockout and changes the security stamp (other sessions end at the next
stamp check, within 5 minutes), and records `user.password_reset` in the audit log (no actor, `via: command-line`).
Exit codes: `0` done, `1` failed (unknown email, rejected password, database not reachable or not migrated), `2` usage.
The command never migrates: start the Api once first. Service: `IAccountRecoveryService`; error `AUTH_USER_NOT_FOUND`
(404) only reaches the command's output.

## Error codes

| Code | Status | Meaning | Client action |
|---|---|---|---|
| `UNAUTHORIZED` | 401 | No valid session on any protected endpoint | Go to `/login?redirect=<page>` |
| `FORBIDDEN` | 403 | Signed in, but the role is not allowed; or an unsafe request (POST/PUT/PATCH/DELETE) from another origin (`Sec-Fetch-Site` not `same-origin`) | Show "not allowed" |
| `AUTH_INVALID_CREDENTIALS` | 401 | Unknown email or wrong password (same answer for both) | Show the message on the login form |
| `AUTH_LOCKED_OUT` | 403 | 5 failed attempts; locked for 5 minutes | Show the message; retry later |
| `AUTH_SETUP_COMPLETED` | 409 | Setup was already done | Go to `/login` |
| `AUTH_SESSION_EXPIRED` | 401 | The cookie's user no longer exists | Go to `/login` |
| `AUTH_USER_NOT_FOUND` | 404 | `reset-password` only: no user has the email | Not returned by any endpoint |

Password rules (Identity defaults, minimum length 8): at least one digit, one lower-case and one upper-case letter
and one symbol. Violations come back as `VALIDATION_FAILED` with `details.password`; a rejected email (e.g. already
used) with `details.email`. Password checks run one at a time, so concurrent guesses all count towards the lockout.
