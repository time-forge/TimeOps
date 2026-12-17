# Two-factor authentication: design

Status: agreed 2026-12-17. Item SEC-22 of `docs/security.md` (passkeys are not part of it).

## Goal

A stolen password alone must not open TimeOps: a system admin's sign-in is a root shell on every managed server. After
the password, TimeOps asks for a 6-digit code from an authenticator app on the person's phone or in their password
manager. Any app for TOTP (RFC 6238) works; TimeOps calls no outside service and needs no Internet for it.

## Behaviour

**Turn on** (account menu → Two-factor authentication): type the password, scan the QR code (or copy the key), type one
code. Only a right code turns it on, so a phone with a wrong clock cannot lock anyone out. TimeOps then shows 10 recovery
codes, once. The other sessions and all open terminals of the user end, as after a password change.

**Sign in:** email and password as today. With two-factor on, the same page then asks for the code. "Use a recovery code"
accepts one of the 10; each works once.

| Case | What happens |
|---|---|
| New phone, old one still works | Set up again: password + a code of the old one. The old key works until the new one is confirmed |
| Phone lost | Sign in with a recovery code, then set up again with another recovery code |
| Phone and recovery codes lost | A system admin resets it on the Users page, or `reset-password` on the host turns it off |
| Few recovery codes left | The page shows how many; "New recovery codes" replaces all of them (password + code) |
| Turn off | Password + a code; refused while it is required for this user |

**Required or not:** optional at first. Settings → Security has "Require two-factor authentication": `Nobody` (default),
`System admins`, `Everyone`. A system admin must have it on before choosing one of the last two. A user it is required
for and who has not set it up can still sign in, but reaches only the setup page until it is done.

**Not affected:** access tokens (MCP), because a tool cannot type a code. Creating one will ask for the password again
with SEC-23.

## Approaches

**Checking codes and storing the key**

1. **Own table and a small TOTP check over .NET's HMAC (chosen).** About 30 lines, tested with the RFC's own vectors. The
   key is encrypted with `ISecretProtector`, recovery codes are stored as hashes, and a used code is refused.
2. Identity's built-in authenticator. Less code, but it stores the key and the recovery codes readable in `user_tokens`,
   and answers only yes or no, so a code someone has just seen could be used again. Fixing both means replacing most of it.
3. A TOTP package. It would replace only those 30 lines.

**The second step of signing in**

1. **The same request again, with the code (chosen).** The page keeps the password in memory and sends `POST /auth/login`
   with `code`. No half-signed-in state to store, protect or expire, and the sign-in rate limit covers the codes too.
2. A short-lived cookie between the two steps. The usual way, but a second cookie, endpoint and rate limit to protect.

## Rules that must hold

- The key leaves TimeOps only in the answer of the setup request. Key, codes and recovery codes are never logged or
  audited.
- A code is accepted for its own 30 seconds and one step before and after. Once used, that step and every earlier one are
  refused. This and the single use of a recovery code are one conditional `UPDATE` each, not a check in memory.
- A wrong code or recovery code counts towards the same lockout as a wrong password (5 failures, 5 minutes), on every
  endpoint that takes one.
- **The right password without a code does not reset the failure count.** Otherwise someone who has the password could
  alternate between the two and try codes without end. Only a password together with a code resets it, so changing the
  password does not either while two-factor is on.
- That a code is needed is said only after the right password.
- "Required" is enforced by the Api on every request and hub of a cookie session, not by the UI. An unreadable setting
  means "Everyone", never "Nobody". (Changed in step 4: an error would refuse every request, also the one that repairs it.)

## Api

Under `/api/v1/auth`, signed in, except login:

| Method | Route | Body → success |
|---|---|---|
| POST | `/login` | `LoginRequest` + optional `code`, `recoveryCode` → as today; 401 `AUTH_TWO_FACTOR_REQUIRED`, 401 `AUTH_TWO_FACTOR_INVALID` |
| GET | `/two-factor` | → `{ enabled, enabledAt, recoveryCodesLeft, required }` |
| POST | `/two-factor/setup` | password, and a code when already on → `{ key, uri }`; valid 10 minutes |
| POST | `/two-factor/enable` | `{ code }` → `{ recoveryCodes }` + renewed cookie |
| POST | `/two-factor/recovery-codes` | password + code → `{ recoveryCodes }` |
| POST | `/two-factor/disable` | password + code → 204 + renewed cookie |

"Code" means a code of the app or a recovery code everywhere except `enable`, which needs the app's. These endpoints answer
400 `AUTH_WRONG_CODE` for a missing or wrong one (the session is fine).

- `DELETE /api/v1/admin/users/{userId}/two-factor` (system admins, not for their own account) → 204; ends the user's
  sessions and terminals. The admin does not learn or change the password.
- `UserResponse.twoFactorEnabled`.
- `GET` / `PUT /api/v1/admin/settings/two-factor`: the requirement, with a change token.
- 403 `AUTH_TWO_FACTOR_SETUP_REQUIRED` while a required setup is missing, on everything but the endpoints of sign-in, the
  own password and two-factor. They are marked one by one (changed in step 4 from "all of `/auth/*`"): `/auth/tokens` lies
  below it, and an access token needs no code.

## Data

Migration `AddTwoFactor` on both providers. Identity's `users.two_factor_enabled` stays the one switch.

- `user_two_factor`: `user_id` (key, cascade), `key_ciphertext`, `last_used_step`, `enabled_at`, `pending_key_ciphertext`,
  `pending_expires_at`. Purpose `two-factor-key`, bound to the user id: a row copied to another user does not decrypt.
- `user_recovery_codes`: `user_id` + `code_hash` (key, cascade), `used_at`. Codes are 80 random bits (`XXXX-XXXX-XXXX-XXXX`),
  so a SHA-256 hash is enough even against someone with a copy of the database.
- The requirement is a section of the `settings` table (installation-wide), not a new table.

## Code

- **`Core/TimeOps.Security/TwoFactor/`:** the pure part, reusable by other applications: creating a key, computing and
  checking a code (it returns the matched step, the caller stores it), the `otpauth://` URI, creating and hashing recovery
  codes. No storage, no encryption, no users.
- **Application / Infra:** `ITwoFactorService` (setup, enable, disable, recovery codes, reset), used by `AuthService` for
  the check at sign-in; a repository for both tables. `AccountRecoveryService` also removes two-factor.
- **Api:** endpoints above; one check after authentication for the requirement.
- **Audit:** `user.two_factor_enable`, `user.two_factor_disable`, `user.two_factor_reset`, `user.recovery_codes_create`,
  `user.recovery_code_use`.
- **UI:** second step on the sign-in page; page `/account/two-factor`; badge and "Reset two-factor" on the Users page; the
  requirement in Settings → Security. The QR code is drawn in the browser with `qrcode.react` (ISC, no dependencies); the
  key is never sent to a QR service.
- **Docs:** user guide (turn on, new phone, lost phone), `reset-password.md`, `docs/api/auth.md`, `docs/api/users.md`,
  `docs/database.md`, `docs/security.md`.

## Steps

Each one is reviewed and committed on its own, and leaves TimeOps usable:

1. Backend: table, TOTP, setup, sign-in, recovery codes, `reset-password`.
2. UI: sign-in step and account page. Two-factor can be used from here.
3. Reset by a system admin: Api and Users page.
4. The requirement: setting, enforcement, UI.

## Tests

- RFC 6238 vectors; one step early and late accepted, two steps refused.
- A used code refused, also by two requests at the same moment; the same for a recovery code.
- Wrong codes lock the account; the right password in between does not reset the count.
- The key in the database is not readable; another user's code is refused.
- `reset-password` and the admin's reset turn it off; other sessions end.
- Required: every endpoint and hub refused until the setup is done, the marked endpoints open, `/auth/tokens` not.
- SQLite and Postgres; browser check with codes computed from the key.

## Known limits

- A fake sign-in page can still pass on a code at once. Only passkeys stop that (later).
- Server and phone need the right time (NTP on the server).
- One key per user. Two devices work by scanning the same QR code during setup.
- Signing in with two-factor takes two of the 20 attempts per minute of an address.
- A system admin can remove another user's second factor. It is audited, and the password is still needed to sign in.
