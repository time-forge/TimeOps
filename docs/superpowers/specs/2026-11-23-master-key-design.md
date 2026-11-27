# Master key for the key ring (design, 2026-11-23)

**Status:** phase 1 built (2026-11-23): `Infra/Security` (`EncryptionOptions`, `MasterKey`, `IMasterKeySource`,
`MasterKeyCipher`, `MasterKeyXmlEncryptor` / `Decryptor`, `KeyRingProtection`), `Api/Configs/EncryptionConfig`
(validation on start, `appsettings.{Environment}.local.json`), tests `FeatureTests/SecurityTest/MasterKeyTests` on
SQLite and Postgres. Phase 2 (rotation) not started: backlog in `docs/roadmap.md` §9.1.

TimeOps encrypts every stored secret (credentials, kubeconfigs, workspace secrets, application YAML / values) through
`ISecretProtector`, implemented with ASP.NET Data Protection. Data Protection's **key ring** is stored in the same
database (`data_protection_keys`) **as plain XML**, so a copied database or backup decrypts every secret by itself.
`docs/database.md` records this as a known limitation to fix "before production use of server mode".

This design keeps the key ring in the database but encrypts it with a **master key that never enters the database**:
envelope encryption, the model of ObjectStore (`ObjectStore:MasterKey`), Grafana (`secret_key`), GitLab
(`gitlab-secrets.json`), n8n (`N8N_ENCRYPTION_KEY`) and Laravel (`APP_KEY`). A database without its master key is
useless; restoring needs both.

## Current state

| Piece | Today |
|---|---|
| Secret encryption | `DataProtectionSecretProtector` (`Infra/Security`), scheme `dp1`, purpose chain `TimeOps.Secrets` + workspace id + purpose. Data Protection's default algorithm: AES-256-CBC + HMAC-SHA256 |
| Key ring | `AddDataProtection().SetApplicationName(...).PersistKeysToDbContext<AppDbContext>()` (`InfraSetup.AddTimeOpsData`); keys rotate every 90 days; **no `IXmlEncryptor`**: each key's material is plain XML in `data_protection_keys.xml` |
| Other users of the key ring | ASP.NET Core Identity's sign-in cookie (and antiforgery, if used): they read the same key ring |
| Swap point | `ISecretProtector` (Application/Abstractions); ciphertext `<scheme>:<payload>`, `Decrypt` dispatches on the scheme |

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Model | **Envelope.** The key ring stays in the database (rotation, several Api replicas on Postgres, no extra volume); every key's XML is encrypted with the master key before it is stored | Fixes the leak without moving the key ring or touching stored secrets |
| Secret algorithm | **Unchanged**: Data Protection (`dp1`), AES-256-CBC + HMAC-SHA256, key rotation as today | It is sound; the problem is where the key lives, not the cipher. Stored ciphertext stays valid, nothing is re-encrypted |
| Key ring encryption | A custom `IXmlEncryptor` / `IXmlDecryptor` pair: **AES-256-GCM** with the master key. Payload: version byte (`1`), key id (first 4 bytes of SHA-256 of the master key), 12-byte nonce, 16-byte tag, ciphertext; associated data = the constant `TimeOps.DataProtection.KeyRing.v1` | Authenticated; the key id turns "wrong master key" into a clear error instead of a generic decrypt failure. Same layout as ObjectStore's `AesGcmSecretProtector` |
| Master key | **32 random bytes**, given as Base64 (`openssl rand -base64 32`, 44 characters). Never stored in the database, never logged, never returned | Same format as ObjectStore: one procedure for both products |
| Where it comes from | Port `IMasterKeySource` (`Infra/Security`), one implementation today: options section **`Encryption`**: `Encryption:MasterKey` (Base64). **Changed 2026-11-27:** the `MasterKeyFile` option was removed (one way in; a committed key in `appsettings.json` next to a mounted file made the Api refuse to start). Kubernetes passes the Secret as the env var (`secretKeyRef`); the Api removes `Encryption__*` from its process environment once read, so helm and git never inherit it | One setting, no precedence to reason about; KMS / Vault / OS keychain later are new `IMasterKeySource` implementations, nothing else changes |
| Required? | **Required on every Api, Development included**: TimeOps never creates one. Missing → startup fails with a message naming `Encryption:MasterKey`, the command `openssl rand -base64 32`, and where to put it: `appsettings.Development.local.json` on a development machine, the environment variable `Encryption__MasterKey` elsewhere (Kubernetes: from a Secret through `secretKeyRef`). **CLI / desktop** (later, separate decision): a key in the OS keychain or `~/.timeops/master.key` | One rule everywhere; whoever runs TimeOps knows where the key lives (ObjectStore: "never creates one") |
| Local settings file | **Changed 2026-11-27:** Git ignores `appsettings.json` and `appsettings.Development.json`; the only committed settings file is `appsettings.Sample.json` (no secrets). Developers copy it to `appsettings.json` and set the key there; the Docker build renames the sample to `appsettings.json` and the key comes from the environment. The former `appsettings.{Environment}.local.json` loading is removed | One template, nothing secret can be committed by editing a tracked file |
| Existing databases | On start, **after migrations and before anything reads the key ring**, every `data_protection_keys` row whose XML is not yet encrypted is encrypted with the master key and saved (one transaction). Idempotent; logs the number of keys protected (never their content) | Upgrading keeps every secret and every sign-in cookie; no ciphertext rewrite |
| Plain keys and no master key | Covered by "Required": the Api refuses to start; the message adds that existing keys will be protected on the first start with a key | No silent downgrade; the operator decides once |
| Wrong master key | Startup reads the key ring once; a decrypt failure stops the Api: "the database was protected with master key `<id>`, the configured key is `<id>`" (ids only) | Fails at start, not on the first secret a user opens |
| Rotation of the master key | Host command `TimeOps.Api rotate-master-key --new-key-file <path>` (the configured key is the old one): decrypts every row, encrypts with the new key, one transaction; then the operator swaps the configuration. Not an endpoint (host access is the authorization, like `reset-password`) | Rare, offline-capable, no UI attack surface. **Built after** the first part (phase 2 below) |
| Swap point for later algorithms | `ISecretProtector` stays the only door. A future scheme (e.g. `ag1`: AES-GCM per secret under a data key, or a KMS) is a new implementation; `Decrypt` keeps reading `dp1` | Already designed for it (versioned ciphertext) |
| Backups | A database backup no longer exposes secrets alone, but **restore needs the master key**. age encryption of backups stays recommended (defence in depth: the database also holds users, audit, configuration) | Same rule as ObjectStore: keep the master key apart from the data, in two places |

## Components (Infra/Security, no new project)

| Type | Role |
|---|---|
| `EncryptionOptions` | Section `Encryption`: `MasterKey`. Bound by the Api host with `ValidateOnStart` (required, Base64 of 32 bytes) |
| `IMasterKeySource` / `ConfiguredMasterKeySource` | Returns the 32-byte key (and its 4-byte id) from `EncryptionOptions`; never generates one |
| `MasterKeyXmlEncryptor` / `MasterKeyXmlDecryptor` | `IXmlEncryptor` / `IXmlDecryptor` for Data Protection, AES-256-GCM as above. The decryptor is activated by Data Protection (constructor with `IServiceProvider`) |
| `KeyRingProtection` | Startup step called by `DatabaseInitializer` right after migrations: protect plain rows, then load the key ring once (fail fast on a wrong key) |
| `InfraSetup.AddTimeOpsData` | `services.Configure<KeyManagementOptions>(o => o.XmlEncryptor = …)` next to `PersistKeysToDbContext` |

`KeyRingProtection` touches `AppDbContext` directly: it is an adapter / startup step like `DatabaseInitializer`, not a
business service (`.claude/rules/backend.md`: only repositories and adapters touch EF).

Nothing else changes: `DataProtectionSecretProtector`, `SecretScope`, the purposes, the `dp1` payloads and every
service using `ISecretProtector` stay as they are.

## Hosts and deployment

| Where | Change |
|---|---|
| `dotnet run` (Development) | Once per machine: `cp appsettings.Sample.json appsettings.json` in `backend/Src/TimeOps.Api`, then set `Encryption:MasterKey` (`openssl rand -base64 32`) |
| Docker | `docker run … -e Encryption__MasterKey="$(cat timeops-master.key)"` or `--env-file`. `docs/releases.md` "Run the image" shows it |
| `deploy/k8s/timeops.yaml` | A Secret `timeops-master-key` (created with `kubectl create secret`, never in the file), passed as `Encryption__MasterKey` through `valueFrom.secretKeyRef` |
| Backup CronJob | Unchanged (copies the database; the key is not in it) |
| Restore | Needs the database **and** the same master key; the backup guide and the ObjectStore backup walkthrough say so |

## Phases

1. **Protect the key ring**: options, `IMasterKeySource`, XML encryptor/decryptor, startup protection of plain rows,
   fail-fast checks, `appsettings.{Environment}.local.json` loading, Docker / Kubernetes / docs.
2. **Rotate the master key**: `TimeOps.Api rotate-master-key` host command.
3. Later, separate designs: other key sources (KMS, Vault, OS keychain for desktop); a new secret scheme if ever
   needed.

## Tests

- **Unit** (Infra): encrypt → decrypt round trip; wrong key → error naming both key ids; tampered payload / tag →
  failure; unknown version byte → failure; `EncryptionOptions` validation (none, both, bad Base64, wrong length, file
  with Base64 or raw bytes).
- **Integration, SQLite and Postgres**: the factories configure a fixed test master key.
  - New database: keys are written encrypted (`data_protection_keys.xml` contains no plain `<masterKey>` element).
  - Upgrade: a database seeded with plain key rows and a secret encrypted under them → start with a master key →
    rows encrypted, the secret still decrypts, a sign-in cookie issued before still works.
  - Restart with another master key → startup fails with the key-id message.
  - No master key (any environment) → startup fails with the message naming the setting, the `openssl` command and
    `appsettings.Development.local.json`; nothing is written to the database.
  - `appsettings.{Environment}.local.json` is loaded and overrides `appsettings.{Environment}.json`.
- Existing suites keep passing unchanged (they go through `ISecretProtector`).

## Documentation to update with the change

- `AGENTS.md` Decisions: a **Master key** row (envelope, `Encryption:*`, required outside Development).
- `docs/database.md`: the **Key ring** row (no longer a limitation), `data_protection_keys` (XML is encrypted), the
  "later" list.
- `.claude/rules/backend.md` "Secrets": the key ring is protected by the master key; nothing but `IMasterKeySource`
  reads it.
- `docs/releases.md` (run the image, Kubernetes), `deploy/k8s/timeops.yaml`, `docs/user-guide/backup.md` and
  `walkthroughs/timeops-backup-objectstore.md` (restore needs the master key; keep it apart from backups, in two places),
  `docs/api/auth.md` / reset-password if the host command section lists host commands.

## Agreed (2026-11-23)

- Section name `Encryption` (`Encryption:MasterKey`).
- No generated key anywhere: a missing master key stops the Api, Development included; developers put theirs in the
  git-ignored `appsettings.json` (copied from `appsettings.Sample.json`).
