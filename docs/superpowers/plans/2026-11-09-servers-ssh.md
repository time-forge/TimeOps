# Servers over SSH Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.
> **Never commit** (AGENTS.md "Git"): every task ends with the suite green and the diff left uncommitted.

**Goal:** Add servers over SSH (password or key), test connection with host key pinning, facts, scheduled metrics.

**Architecture:** SSH.NET connector + pure facts/metrics parsers in `TimeOps.Provisioning`; credentials encrypted via
`ISecretProtector`; `Server`/`Credential`/`ServerMetricSample` in Domains; services in Infra; endpoints + a
`BackgroundService` sampler in the Api.

**Tech Stack:** .NET 10, SSH.NET, EF Core (SQLite + Postgres), ASP.NET Data Protection, xunit v3.

**Spec:** `docs/superpowers/specs/2026-11-09-servers-ssh-design.md` (UI contract:
`docs/superpowers/prompts/2026-11-09-servers-ui.md`).

## Global Constraints

- `TimeOps.Provisioning` references only SSH.NET and `Microsoft.Extensions.*.Abstractions`; no TimeOps project.
- Remote commands are fixed strings; host/port/user only reach `ConnectionInfo`.
- Secrets only through `ISecretProtector`; never in logs, responses, exceptions.
- Every string column bounded; UTC `DateTime`; both migrations; `docs/database.md` + `docs/api/servers.md` updated.
- Routes `/api/v1/workspaces/{workspaceId:guid}/servers`; every repository method takes `workspaceId` except
  `ListMonitoringTargetsAsync` and `DeleteSamplesBeforeAsync` (documented worker exceptions).
- Monitoring defaults: interval 30 s (min 10), retention 60 min, parallelism 4, connect timeout 10 s.

## Review Focus

- Create with a fingerprint that differs from what the server presents → 409, nothing saved (Task 4 test).
- Server's host key changes after save → monitor marks `warning`, never reads metrics (Task 5 test).
- Response bodies never contain password/private key/passphrase (Task 4 test greps the JSON).
- Server of workspace A requested under workspace B → 404 (Task 4 test).
- Metrics script on a box without `k3s`/`docker` or with BusyBox tools → parser returns nulls, not an exception
  (Task 1 tests).

---

### Task 1: Provisioning SSH + facts/metrics parsers

**Files:** `Directory.Packages.props` (SSH.NET), `Src/TimeOps.Provisioning/{Ssh,Facts,Metrics}/*`,
new `Tests/TimeOps.Provisioning.Tests` (+ `TimeOps.slnx`).

**Produces:** `SshTarget`, `SshAuth`/`PasswordAuth`/`PrivateKeyAuth`, `HostKeyInfo`, `SshFailure`,
`SshConnectException`, `ISshConnector`, `IRemoteShell`, `CommandResult`, `SshNetConnector`, `SshKeyInspector`,
`MachineFacts`, `FactsCollector`, `FactsParser`, `MachineMetrics`, `MetricsCollector`, `MetricsParser`,
`AddTimeOpsProvisioning(IServiceCollection)`.

- [ ] Tests first: `FactsParser_Ubuntu`, `FactsParser_DebianWithoutK3sOrDocker`, `FactsParser_Alpine_NotSupportedDistro`,
  `MetricsParser_ComputesCpuPercentFromTwoStatSamples`, `MetricsParser_MissingLines_ReturnsNullFields`,
  `KeyInspector_Ed25519/Rsa/EncryptedWithPassphrase/EncryptedWithoutPassphrase_Invalid/Garbage_Invalid`.
- [ ] Implement; `dotnet test` green.

### Task 2: Secret protector

**Files:** `Application/Abstractions/ISecretProtector.cs` (+ `SecretScope`, `SecretPurposes`, JSON extensions),
`Infra/Security/DataProtectionSecretProtector.cs`. Test: `SecretProtectorTests` (round trip; other workspace or
purpose fails; ciphertext starts `dp1:`; plaintext not contained).

### Task 3: Domain, EF, migrations, docs/database.md

**Files:** `Domains/Entities/{Credential,Server,ServerMetricSample,ServerFacts,ServerMetrics}.cs`,
`Domains/Repositories/{ICredentialRepository,IServerRepository}.cs`, `Infra/Configurations/*`,
`Infra/Repos/*`, migrations `AddServers` ×2. Indexes: credentials unique `(workspace_id, name)` where name not null,
alternate key `(workspace_id, id)`; servers unique `(workspace_id, name)`, `(workspace_id, credential_id)`;
samples `(server_id, sampled_at)`, `(sampled_at)` for pruning.

### Task 4: Server CRUD + test connection + settings endpoint

**Files:** `Contracts/Servers/*`, `Application/Features/Servers/*` (services, validators, `ServerErrors`, mappings),
`Application/Features/Settings/*`, `Infra/Services/Servers/*`, `Api/Endpoints/{ServerEndpoints,SettingsEndpoints}.cs`,
`Api/Configs/MonitoringConfig.cs`, JSON enum/polymorphism config, test fake `FakeSshConnector`, tests
`ServerTests`, `TestConnectionTests`, `SettingsTests`.

Tests: list empty; create ok (facts, metrics, status ready, credential summary without secret); create
name taken 409; create wrong fingerprint 409 + nothing saved; create unreachable 502; invalid key 400
`auth.privateKey`; get other workspace 404; update rename without SSH; update auth/host re-pins; delete removes
private credential; test-connection ok/auth_failed/unreachable/timeout/unsupported_os/host_key_changed (serverId)
and kept credential (auth null + serverId); settings returns interval.

### Task 5: Monitoring worker

**Files:** `Application/Features/Servers/IServerMonitoringService.cs`, `Infra/Services/Servers/ServerMonitoringService.cs`,
`Api/Workers/ServerMonitorWorker.cs`. Tests: sample ok updates latest + history; host key changed → warning, no
sample; unreachable → status + reason; prune deletes samples older than retention; detail returns history asc.

### Task 6: Docs, generated types, review, manual E2E

`docs/api/servers.md`, `docs/roadmap.md` checklist, rules (`provisioning.md` test project, `backend.md` worker
exception), UI prompt types aligned with the real contract (`pnpm gen:api`), convention-reviewer + final reviewer,
manual run against `lscr.io/linuxserver/openssh-server` in Docker (password and key).
