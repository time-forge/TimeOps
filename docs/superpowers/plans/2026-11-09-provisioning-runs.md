# Provisioning runs Implementation Plan

> **For agentic workers:** superpowers:executing-plans, inline. **Never commit** (AGENTS.md "Git").

**Goal:** Apply YAML profiles to servers as restart-safe runs with live SignalR logs.
**Spec:** `docs/superpowers/specs/2026-11-09-provisioning-runs-design.md`

## Global Constraints

- `TimeOps.Provisioning`: SSH.NET, YamlDotNet, `Microsoft.Extensions.*.Abstractions` only; no persistence.
- Inputs reach commands only as base64-carried env vars; sensitive values masked everywhere.
- Runs: DB is the truth; owner + lease; interrupted only by expired lease; never re-run automatically.
- One DB write per state change, logs in chunks; SignalR events carry a per-run sequence.
- Every string column bounded; both migrations; docs (`docs/database.md`, `docs/api/runs.md`) in the same change.

## Review Focus

- A hostile input value (`'; rm -rf / #`, `$(reboot)`) is never interpreted by the remote shell (Task 1 test).
- A sensitive input/output never appears in stored logs, step messages or SignalR lines (Tasks 1, 3 tests).
- Two "Apply" clicks on the same server → second is 409, never two concurrent runs (Task 3 test).
- Api restart during a run → that run becomes `interrupted` only after its lease expired (Task 3 test).
- A client that subscribes late or reconnects sees every line exactly once (Task 4 test + manual).

## Tasks

1. **Engine** — YamlDotNet; `Profiles/` (model, strict parser, embedded built-ins `hello`, `base`, `k3s-server`,
   `ProfileCatalog`), `Engine/` (`ProvisionEngine.ApplyAsync(shell factory, profile, inputs, options, reporter,
   ct)`, `IProvisionReporter`, script builder, masker), `IRemoteShell.RunStreamingAsync`. Unit tests first.
2. **Domain + EF** — `ProvisionRun`, `ProvisionRunStep`, `ProvisionRunLog`; repository; migrations `AddRuns` ×2;
   `docs/database.md`.
3. **Runs services + worker** — contracts, `IRunService` (start, list, get, logs, cancel), `IRunExecutionService`,
   `IRunQueue`, `IRunEvents` port, reporter (seq, chunks, cap), `RunWorker` (recover, claim, lease, concurrency,
   cancel registry), `ProvisioningOptions`; endpoints; integration tests.
4. **SignalR** — `RunsHub`, `SignalRRunEvents`, live buffer replay; integration test with the SignalR client.
5. **UI** — profiles + runs services/hooks, Provision dialog on server detail, Runs list (real), run detail with
   steps + xterm stream (`useRunStream`), remove runs mocks; manual check with `hello` on Docker.
6. **Docs + review** — `docs/api/runs.md`, rules, roadmap checklist; convention-reviewer + final reviewer; fix pass.
