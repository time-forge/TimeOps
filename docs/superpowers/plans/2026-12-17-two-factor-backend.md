# Two-factor authentication, step 1 (backend): implementation plan

**Goal:** a user can turn two-factor on through the Api and then needs a code to sign in.
**Spec:** `docs/superpowers/specs/2026-12-17-two-factor-design.md`, step 1 of "Steps".

## Constraints

- `TimeOps.Security`: no package, no ASP.NET, AOT. Application / Infra: no ASP.NET. Services never use `AppDbContext`.
- 20-byte key, HMAC-SHA1, 6 digits, 30 seconds, one step of tolerance; 10 recovery codes of 80 bits; setup valid 10 minutes.
- Migrations on both providers. Agents do not commit.

## Tasks (each: failing test, code, green)

- [x] **1. Pure part**, `Core/TimeOps.Security/TwoFactor/`: `Base32`, `Totp` (`CreateKey`, `Compute`, `Match` → matched step or
  null, `CreateUri`), `RecoveryCodes` (`Create`, `Hash`). Tests: RFC 6238 vectors, tolerance, used step, malformed input.
- [x] **2. Storage:** `UserTwoFactor`, `UserRecoveryCode`, `ITwoFactorRepository` (`TryUseStepAsync`,
  `TryUseRecoveryCodeAsync`: one conditional `UPDATE` each), configurations, migration `AddTwoFactor` twice.
- [x] **3. Use cases:** `ITwoFactorService` (status, setup, enable, recovery codes, disable, check), errors, audit, endpoints
  under `/auth/two-factor`.
- [x] **4. Sign-in and recovery:** `LoginRequest.Code` / `RecoveryCode`; `reset-password` turns two-factor off.
- [x] **5. Docs, full suite on SQLite and Postgres, convention review.**

## Decided while planning

- Signed-in endpoints answer 400 `AUTH_WRONG_CODE` for a missing or wrong code (like `AUTH_WRONG_PASSWORD`: the session is
  fine); only sign-in answers 401.
- Changing the password of a user with two-factor does not reset the failure count either: it needs no code, so it would be a
  way to keep guessing codes from a stolen session.

## Review focus

- Two sign-ins with the same code at the same moment: one wins.
- A setup that was started and never confirmed changes nothing at sign-in.
- Setting up again: the old key works until the new one is confirmed, then never again.
- Codes typed with spaces, recovery codes in lower case or without the dash are accepted.
