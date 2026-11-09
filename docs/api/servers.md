# Servers API

Machines TimeOps reaches over SSH. All routes are workspace-scoped and need a session (`docs/api/auth.md`).
Design: `docs/superpowers/specs/2026-11-09-servers-ssh-design.md`. Types: `pnpm gen:api` (`ServerSummaryResponse`,
`ServerDetailResponse`, …). Enums are snake_case strings; numbers are JSON numbers (strings are rejected).

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/servers` | `ServerSummaryResponse[]` (name order) | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/servers/{id}` | `ServerDetailResponse` | 404 `SERVER_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/servers/test-connection` | `TestConnectionRequest` → `TestConnectionResponse` (200 for every SSH outcome) | 400 `VALIDATION_FAILED` / `SERVER_INVALID_KEY` / `SERVER_CREDENTIAL_NEEDED`, 404 `SERVER_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/servers` | `CreateServerRequest` → `ServerDetailResponse` | 400 `VALIDATION_FAILED` / `SERVER_INVALID_KEY` / `SERVER_UNSUPPORTED_OS`, 404 `WORKSPACE_NOT_FOUND`, 409 `SERVER_NAME_TAKEN` / `SERVER_CREDENTIAL_NAME_TAKEN` / `SERVER_HOST_KEY_MISMATCH`, 502 `SERVER_CONNECTION_FAILED` |
| PUT | `/api/v1/workspaces/{ws}/servers/{id}` | `UpdateServerRequest` → `ServerDetailResponse` | as create, + 400 `SERVER_CREDENTIAL_NEEDED`, 404 `SERVER_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/servers/{id}` | 204; also deletes its metrics history and its credential when no other server uses it (named or not, for now) | 404 `SERVER_NOT_FOUND` |
| GET | `/api/v1/settings/ui` | `UiSettingsResponse { serverMetricsRefreshSeconds }` | |

## Bodies

- `auth` (`ServerAuth`) is polymorphic on `method`: `{ method: "password", password }` or
  `{ method: "ssh_key", privateKey, passphrase }` (OpenSSH or PEM key text; `passphrase` null when unencrypted).
  Limits: password 1000, key 8000, passphrase 500 characters.
- `TestConnectionRequest { serverId, host, port, username, auth }`.
  - `auth` set: any host key is accepted and reported (first contact). With `serverId` and the same host + port,
    a key different from the pinned one gives `ok: true, hostKeyChanged: true` and a warning `message`.
  - `auth: null` = use the stored credential of `serverId`: **only for the same host and port** (otherwise 400
    `SERVER_CREDENTIAL_NEEDED`) and **only to the pinned host key**: a different key is refused during the
    handshake, before the secret is sent (`ok: false, failure: "host_key_changed"`, presented `hostKey`).
- `TestConnectionResponse { ok, failure, message, hostKey, facts, latencyMs, hostKeyChanged }`: `ok` true →
  `hostKey`, `facts`, `latencyMs`; false → `failure` (`unreachable` | `timeout` | `auth_failed` |
  `host_key_changed` | `unsupported_os`) + `message`, `hostKey` when the handshake got that far. Never saves.
- `CreateServerRequest { name, host, port, username, auth, credentialName, trustedHostKeyFingerprint }`: the Api
  connects again and **requires exactly the trusted fingerprint** (409 `SERVER_HOST_KEY_MISMATCH` otherwise), reads
  facts and a first metrics sample, then saves. `credentialName` set = reusable credential; null = private.
- `UpdateServerRequest { name, host, port, username, auth, trustedHostKeyFingerprint }`: `auth: null` keeps the
  credential (same host and port only, else 400 `SERVER_CREDENTIAL_NEEDED`). A rename alone does not connect; any
  connection change or a new trusted fingerprint re-connects and re-pins.
- Secrets are never returned: `credential { id, name, authMethod, keyAlgorithm, keyFingerprint }`.

## Error codes

| Code | Status | Meaning | UI |
|---|---|---|---|
| `SERVER_NOT_FOUND` | 404 | Missing or in another workspace | Not found state |
| `SERVER_NAME_TAKEN` | 409 | Name used in this workspace | Under **Name** |
| `SERVER_CREDENTIAL_NAME_TAKEN` | 409 | Credential name used in this workspace | Under **Credential name** |
| `SERVER_HOST_KEY_MISMATCH` | 409 | The server presented another key than the trusted one | Alert; test again |
| `SERVER_CONNECTION_FAILED` | 502 | SSH failed on save (message says why) | Alert |
| `SERVER_UNSUPPORTED_OS` | 400 | Not Linux | Alert |
| `SERVER_INVALID_KEY` | 400 | Key unreadable or wrong passphrase; `details["auth.privateKey"]` | Under the key |
| `SERVER_CREDENTIAL_NEEDED` | 400 | A kept credential was asked for another host or port | Ask for the password/key |

## Status and monitoring

`status`: `unverified` (saved, not sampled) → `ready` (sample ok, Ubuntu/Debian) | `warning` (other Linux
distribution, host key changed, unreadable metrics; see `statusReason`) | `unreachable` (connect, authentication or
command failure). The Api samples every server every `Monitoring:SampleIntervalSeconds` (default 30) with the
**pinned** host key only and keeps `Monitoring:RetentionMinutes` (default 60) of history (`metricsHistory`, oldest
first). A sample taken while the user changed or deleted the server is discarded (`servers.connection_version`). A
changed host key stops sampling until the user edits the server, enters its credential and trusts the new key.
The UI polls at `serverMetricsRefreshSeconds` (fallback 30).

## Storage

- `metrics.filesystems` (latest sample only): every real mounted filesystem — block devices (no loop), zfs/btrfs,
  and always `/` (also a container's overlay root); bind mounts of the same device are listed once. `diskUsedBytes`
  / `diskTotalBytes` stay the `/` totals (history charts). The UI's "Disk" is the **fullest** filesystem.
- `facts.disks` (gathered on test, create and update): block devices from `/sys/block` (no loop, ram, zram, dm,
  md, sr), mounted or not, with `kind` (`ssd` | `hdd` | `unknown`), `model`, and partitions with their mount point
  (null = not mounted). Example: a VPS booted into its provider's rescue system shows the small rescue disk mounted
  at `/` and the real disk "not mounted".
- Values from the machine are bounded (200 characters, 32 disks / partitions / filesystems).
