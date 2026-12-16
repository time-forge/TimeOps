# Lock and delete users: design

Status: agreed 2026-12-16. The last piece of part 4 of SEC-30 (`2026-12-15-workspace-members-design.md`).

## Goal

A system admin can stop a person from using TimeOps: **lock** for someone away or an account that may be compromised
(undone with **unlock**), **delete** for someone who left for good. Both count from the person's next request.

## Behaviour

| | Lock | Delete |
|---|---|---|
| Sign-in, open sessions, access tokens | Refused from the next request | Refused from the next request |
| Open terminals | Closed | Closed |
| Roles and access tokens | Kept; tokens work again after unlocking, the person signs in again | Deleted |
| Undo | Unlock | None; a new user with the same email starts empty |
| Runs and builds already started | Go on: a run was allowed when it was started | Same |
| History (audit log, created by) | Kept | Kept: both store the name, without a foreign key |

- System admins only, and never their own account (409 `USER_OWN_ACCOUNT`): one system admin always remains, except when
  the last two lock or delete each other at the same moment (not guarded, as for roles).
- Sign-in tells that the account is locked (403 `AUTH_ACCOUNT_LOCKED`) only after the right password. With a wrong one
  the answer stays 401, so nobody can probe for locked accounts.
- `reset-password` on the host also unlocks: it is the way back when the system admins locked each other.
- Locking twice, or unlocking a user who is not locked, changes nothing and is not audited.

## Approaches

1. **Own column `users.locked_at`, checked on every request (chosen).** One small query per signed-in request.
2. Identity's `lockout_end` far in the future. Rejected: it is the five-minute lock after wrong passwords, which access
   tokens ignore on purpose (anyone who knows an email can trigger it).
3. Only change the security stamp. Less code, but open sessions would live up to 5 minutes longer.

## Code

- **Domain:** `User.LockedAt`; `IUserRepository.IsActiveAsync`, `TryLockAsync`, `TryUnlockAsync`, `TryDeleteAsync`. Each
  write is one statement that also changes Identity's concurrency stamp, so a save of `UserManager` that read the user
  before cannot undo it. Locking changes the security stamp too.
- **Services:** `IUserService.LockAsync` / `UnlockAsync` / `DeleteAsync`; `IAuthService.IsActiveAsync`, called by the
  cookie validation and by hub methods with a workspace; the access token check refuses a locked user.
- **Api:** `POST /admin/users/{userId}/lock`, `POST .../unlock`, `DELETE /admin/users/{userId}`: 204.
  `UserResponse.lockedAt`.
- **Audit:** `user.lock`, `user.unlock`, `user.delete`.
- **Migration:** `AddUserLock` on both providers.
- **UI:** Users page: a Locked badge, lock or unlock, and delete per row (not your own), each with a confirmation; delete
  asks to type the email and suggests locking for a temporary absence.

## Known limits

A page that is already open keeps receiving the live updates it had subscribed to until it reconnects or calls the Api.
The same is true today for a role that is taken away; it belongs to SEC-24.

A session that made no request during a lock shorter than 5 minutes works after the unlock until its next stamp check,
at most 5 minutes after the last one.

## Order

Domain and migrations, services, Api, tests on both providers, docs, then the UI.
