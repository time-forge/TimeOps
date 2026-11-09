# Servers over SSH: add, test connection, facts, metrics

Date: 2026-11-09. Status: approved in conversation ("plan docs api rồi code native luôn").
UI contract and screens: `docs/superpowers/prompts/2026-11-09-servers-ui.md` (built separately by a UI agent).

## Intent

A user adds a machine like in PuTTY/Termius: host, port, user, and either a password or an SSH private key.
"Test connection" proves the login works and shows the host key fingerprint to trust; only then can the server be
saved. TimeOps then keeps the machine's facts (OS, CPU, RAM, disk, k3s/Docker) and samples its metrics (CPU %,
memory, disk, load, uptime) on a schedule, so the Servers list and detail show live numbers. This is the first
real use of SSH and the base for provisioning (roadmap section 5).

## Goals

- Workspace-scoped CRUD for servers; test connection; host key pinning (TOFU confirmed by the user).
- Credentials (password or private key) in their own table, encrypted with `ISecretProtector`, so they can be
  reused later (no picker UI yet).
- Facts gathered on test, create and update; metrics sampled by a background worker; last hour of samples kept.
- `GET /api/v1/settings/ui` tells the UI how often to poll.

## Non-goals

Credential picker/list endpoints, `become`/sudo, provisioning, cluster membership, web terminal, SignalR push,
CLI. Not installing anything on the server (metrics use read-only commands).

## Anti-goals

- Connecting to a server whose host key differs from the pinned one (always refuse, report it).
- A secret in a log, response, exception or error message.
- User input concatenated into a remote command (host/user/port only go into SSH.NET's connection info; remote
  commands are fixed strings).

## Decisions (from the conversation unless marked "builder's call")

| Topic | Decision |
|---|---|
| Auth methods | Password or SSH private key (+ optional passphrase), pasted or loaded from a file in the UI |
| Credential storage | Own table `credentials` (reusable later); every server references one; `name` null = private to that server |
| Host key | Test connection returns the fingerprint; the user confirms; create/update send `trustedHostKeyFingerprint`; the Api re-connects and requires that exact key, then pins it |
| Metrics | Background worker samples every `Monitoring:SampleIntervalSeconds` (default 30, min 10); UI polls `serverMetricsRefreshSeconds` (= sample interval; UI fallback 30) |
| Form | Dialog (UI agent) |
| Workspace | Routes are `/api/v1/workspaces/{workspaceId}/servers/...` |
| SSH library | SSH.NET inside `TimeOps.Provisioning` (roadmap) — builder's call on version |
| History storage | Table `server_metric_samples`, retention `Monitoring:RetentionMinutes` (default 60); latest sample also stored on the server row for the list — builder's call |
| Status | `unverified` (never sampled) → `ready` (sample ok, Ubuntu/Debian) / `warning` (sample ok, other Linux; or host key changed) / `unreachable` (connect or sample failed) — builder's call |
| Unsupported OS | `uname -s` not `Linux` → test fails with `unsupported_os`; other distributions are allowed with status `warning` — builder's call |
| Duplicate name | 409 `SERVER_NAME_TAKEN` (repo convention), UI maps it onto the name field — builder's call |
| Edit test with kept credential | `TestConnectionRequest` gets `serverId` and nullable `auth` (null = use the stored credential of `serverId`); with `serverId`, a different host key is reported as `host_key_changed` — builder's call |

## Design

### TimeOps.Provisioning (no DB, no ASP.NET)

- `Ssh/`: `SshTarget(Host, Port, Username, SshAuth Auth)`; `SshAuth` = `PasswordAuth(Password)` |
  `PrivateKeyAuth(PrivateKey, Passphrase?)`; `HostKeyInfo(Algorithm, Fingerprint)` with fingerprint
  `SHA256:<base64 no padding>` (OpenSSH format).
- `ISshConnector.ConnectAsync(SshTarget, string? expectedFingerprint, TimeSpan timeout, ct) → IRemoteShell`;
  throws `SshConnectException(SshFailure, message, HostKeyInfo? presented)`, `SshFailure` = `Unreachable`,
  `Timeout`, `AuthFailed`, `HostKeyMismatch`, `InvalidKey`.
- `IRemoteShell : IAsyncDisposable` — `HostKey`, `RunAsync(command, timeout, ct) → CommandResult(ExitCode,
  StdOut, StdErr)`.
- `SshKeyInspector.Inspect(privateKey, passphrase) → (Algorithm, Fingerprint)` or `InvalidKey`.
- `Facts/`: `MachineFacts` record + `FactsCollector.GatherAsync(shell, ct)`: one fixed read-only script
  (`uname`, `/etc/os-release`, `/proc/cpuinfo`, `/proc/meminfo`, `df -B1 /`, `k3s --version`, `docker version`)
  printing `key=value` lines; `FactsParser.Parse(text)` is pure.
- `Metrics/`: `MachineMetrics` record + `MetricsCollector.SampleAsync(shell, ct)`: fixed script reading
  `/proc/stat` twice 1 s apart, `/proc/loadavg`, `/proc/meminfo` (MemTotal − MemAvailable), `df -B1 /`,
  `/proc/uptime`; `MetricsParser.Parse(text)` is pure.
- New test project `Tests/TimeOps.Provisioning.Tests` (xunit v3): parser and key inspector tests, no network.

### Domain

- `Credential : AggregateRoot` — `WorkspaceId`, `Name?` (unique per workspace when set), `Type`
  (`password | ssh_key`), `SecretCiphertext`, `KeyAlgorithm?`, `KeyFingerprint?`, `LastUsedAt?`; `Rotate(...)`,
  `MarkUsed(now)`.
- `Server : AggregateRoot` — `WorkspaceId`, `Name`, `Host`, `Port`, `Username`, `CredentialId`, `HostKeyAlgorithm`,
  `HostKeyFingerprint`, `HostKeyTrustedAt`, `Status`, `StatusReason?`, `Facts?` (owned, JSON), `FactsGatheredAt?`,
  `LatestMetrics?` (owned, JSON), `LastConnectedAt?`; methods `UpdateConnection`, `Rename`, `TrustHostKey`,
  `RecordFacts`, `RecordSample`, `MarkUnreachable`, `MarkHostKeyChanged`.
- `ServerMetricSample` (child, no audit) — `WorkspaceId`, `ServerId`, metric columns, `SampledAt`.
- Repositories: `ICredentialRepository` (`FindAsync`, `NameExistsAsync`); `IServerRepository` (`FindAsync`,
  `ListAsync`, `NameExistsAsync`, `ListMonitoringTargetsAsync` — the one cross-workspace query, for the worker,
  `AddSampleAsync`, `ListSamplesAsync(ws, serverId, since)`, `DeleteSamplesBeforeAsync(cutoff)`).

### Secrets

`ISecretProtector` (Application/Abstractions) + `DataProtectionSecretProtector` (Infra), versioned `dp1:`
ciphertext, `SecretScope(WorkspaceId, Purpose)`, `SecretPurposes.Credential`; `EncryptJson`/`DecryptJson`.
Credential secret JSON: `{ "password": … }` or `{ "privateKey": …, "passphrase": … }`.

### Application / Infra

- `IServerService` (list, get, create, update, delete), `IServerConnectionService.TestAsync`,
  `IServerMonitoringService.SampleAsync(ws, serverId)` + `ListTargetsAsync`, `ISettingsService.GetUiSettings`.
- Create: validate → name free → connect with `expectedFingerprint = trustedHostKeyFingerprint` → facts + first
  metrics sample → encrypt credential → save credential, server (status from sample) and sample.
- Update: name-only changes skip SSH; connection changes (host/port/user/auth or a different trusted fingerprint)
  re-connect with the trusted fingerprint, re-gather facts, re-pin; `auth` null keeps the credential.
- Delete: removes the server, its samples and its credential when private (`name` null).
- Monitoring sample: decrypt → connect with the pinned fingerprint → sample → `RecordSample`; host key mismatch →
  `MarkHostKeyChanged` (status `warning`, reason names the new fingerprint); other failures → `MarkUnreachable`.
- `MonitoringOptions` (`Enabled`, `SampleIntervalSeconds` ≥ 10, `RetentionMinutes` ≥ 5, `MaxParallelism` 1–16,
  `ConnectTimeoutSeconds` 3–60, `CommandTimeoutSeconds`), validated on start.
- Errors (`ServerErrors`): `SERVER_NOT_FOUND` 404, `SERVER_NAME_TAKEN` 409, `SERVER_HOST_KEY_MISMATCH` 409,
  `SERVER_CONNECTION_FAILED` 502 (message = reason), `SERVER_INVALID_KEY` 400 (validation-shaped,
  `details["auth.privateKey"]`).

### Api

- `ServerEndpoints` (group `/workspaces/{workspaceId:guid}/servers`), `SettingsEndpoints` (`/settings/ui`).
- `ServerMonitorWorker` (BackgroundService, `PeriodicTimer`): list targets, sample in parallel
  (`MaxParallelism`), each in its own DI scope; prune samples older than retention; off when `Enabled = false`
  (tests).
- JSON: enums as snake_case strings (`ssh_key`, `host_key_changed`); `ServerAuth` is polymorphic on `method`
  (`password` | `ssh_key`) so the OpenAPI document and generated TS keep the union.

### Tests

Integration tests replace `ISshConnector` with a fake (scripted by host like the UI mocks) and turn the worker
off; they cover every endpoint, every error code, host key pinning (create with wrong fingerprint → 409; monitor
sees a new key → warning), secrets never returned, cross-workspace isolation, private credential deleted with its
server, and the monitoring sample + retention. Provisioning unit tests cover the parsers (Ubuntu, Debian, Alpine,
missing tools) and the key inspector (ed25519, RSA, encrypted key with/without passphrase, garbage). A manual
check runs the Api against a real `openssh-server` container.

## Storage (added after review with the user)

The list's "Disk" is the fullest mounted filesystem (tooltip names it); the detail page has a Storage section with
every real filesystem (latest sample) and every block device from `/sys/block`, mounted or not (facts). Reason: a
VPS in rescue mode showed `/` = 2.9 GB while its 75 GB SSD was not mounted. Host key fingerprints are shown
shortened with a copy button (public values, never hidden).

## Left to the builder

Column lengths, script details, fake connector behaviour, exact messages, index set (documented in
`docs/database.md`).
