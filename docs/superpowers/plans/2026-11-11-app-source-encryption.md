# Application Source Encryption Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Store application YAML / Helm values (and run snapshots) only as `ISecretProtector` ciphertext.

**Architecture:** Entities hold ciphertext; services encrypt on write and decrypt for responses; the run worker
decrypts the run's snapshot before rendering; a startup backfill encrypts legacy plaintext rows.

**Tech Stack:** .NET 10, EF Core (SQLite + Postgres), ASP.NET Data Protection behind `ISecretProtector`.

**Spec:** `docs/superpowers/specs/2026-11-11-app-source-encryption-design.md`

## Global Constraints

- Secrets only through `ISecretProtector`; purposes `app-yaml`, `app-values`; plaintext never logged or stored.
- Byte-exact round trip (no trim, no newline / encoding normalization).
- YAML / values ≤ 64000 UTF-8 bytes; ciphertext columns 90000; kubeconfig ≤ 32000 UTF-8 bytes.
- Migrations for both providers (`EncryptAppSources`), `docs/database.md` updated. No commits.

## Review Focus

1. Every format survives create → GET → run → rollback byte for byte (multi-doc, comments, block scalars, CRLF, tabs, trailing spaces/newlines, Vietnamese, emoji, BOM).
2. No plaintext anywhere in the database after create/update/run/backfill.
3. Largest allowed text (64000 bytes of 3-byte characters) fits the ciphertext column.
4. Legacy plaintext rows are encrypted once at startup; a second start changes nothing.
5. Undecryptable ciphertext never reaches the UI or the renderer as YAML.

### Task 1: Protector round trip + limits

Test `Tests/TimeOps.IntegrationTests/.../SecretProtectorRoundTripTests` (real Data Protection): theory over the formats
of Review Focus 1 → `Decrypt(Encrypt(x)) == x` ordinal; 64000-byte text → ciphertext ≤ `App.SourceCiphertextMaxLength`.
Validators: byte limits (`Utf8Text.ByteCount`, null for invalid UTF-16) for app YAML/values and kubeconfig.

### Task 2: Domain, columns, migrations

`App` / `AppRun`: `YamlCiphertext`, `ValuesCiphertext`, `ReplaceSourceCiphertext(...)`; `AppSnapshot` carries ciphertext;
constants `YamlMaxBytes`, `ValuesMaxBytes`, `SourceCiphertextMaxLength = 90000`; configurations; migrations
`EncryptAppSources` (rename + alter, both providers); `SecretPurposes.AppYaml/AppValues`; `docs/database.md`.

### Task 3: Services

`AppSourceProtection` (Application): encrypt / decrypt pair; `AppService` (create/update/get), `AppRunService`
(detail snapshot), `AppRunExecutionService` (decrypt before render; failure → run failed, fixed message);
`AppErrors.SourceUnreadable`. Tests (`AppSourceEncryptionTests`): `Create_StoresOnlyCiphertext`,
`Create_Get_RoundTripsEveryFormat` (theory), `Run_RendersDecryptedYaml_SnapshotEncrypted`, `Rollback_ReturnsExactOldYaml`,
`Yaml_OverByteLimit_IsBadRequest`, `Yaml_LoneSurrogate_IsBadRequest`, `Get_UndecryptableSource_IsSourceUnreadable`.

### Task 4: Backfill

`Infra/Security/AppSourceBackfill` run by `InitializeTimeOpsDatabaseAsync`; repository methods listing rows whose
columns do not start with the scheme prefix (all workspaces, batches). Tests: `Backfill_EncryptsLegacyPlaintext`,
`Backfill_SecondRun_ChangesNothing`, `Backfill_LegacyRun_StillRenders`.

### Task 5: Docs, review

`docs/database.md`, `docs/api/apps.md` (limits, error), `docs/kubernetes.md`, `.claude/rules/backend.md` (repository
exceptions), `.claude/rules/kubernetes.md`; full suite; convention-reviewer; whole-branch review (opus); one fix pass.
