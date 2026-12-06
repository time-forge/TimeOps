# Provisioning Modules Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Configuration-management modules (`shell`, `package`, `copy`, `ufw`) in the provisioning engine, step keywords
`changedWhen`/`retries`/`delaySeconds`, the three built-in profiles rewritten on them, and a plan-first run UI.

**Architecture:** `TimeOps.Provisioning/Modules/` holds one class per module behind `IModule`; the parser parses
module args strictly at load time; `ProvisionEngine` runs module steps through an `IModuleShell` adapter over its
existing `ExecuteAsync` (same become/timeout/env/masking/logging). Values reach scripts only as `TIMEOPS_MODULE_*`
environment variables. Frontend changes only the run dialog and the run page.

**Tech Stack:** .NET 10, YamlDotNet, xunit v3; React, TanStack Router/Query.

**Spec:** `docs/superpowers/specs/2026-11-10-provisioning-modules-design.md`

## Global Constraints

- **No commits** (AGENTS.md); checkpoints leave the working tree uncommitted.
- `TimeOps.Provisioning` references no other TimeOps project, no EF/ASP.NET.
- No value is concatenated into a remote command: module values go through `TIMEOPS_MODULE_<NAME>` env vars
  (exported base64-decoded by the engine's existing `Script`).
- Every module script starts with the marker line `# timeops-module: <module> <phase>` (added by the engine adapter).
- A module reports `changed` only after re-reading state and confirming it; plan (`checkMode`) never runs an apply phase.
- No magic strings: module names, arg names, phases, env names, messages are constants.
- No DB schema change.
- `cd backend && ~/.dotnet/dotnet test --solution TimeOps.slnx` green except the known pre-existing
  `RunsHubTests.Subscribe_ReceivesEveryLineOnce_StepsAndFinalStatus`; `cd frontend && pnpm lint && pnpm typecheck &&
  pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"` green.

## Review Focus

1. **`copy` content with `$HOME`, `$(…)`, quotes, trailing newline, non-ASCII** must land byte-for-byte → test in Task 2.
2. **`package` name that is an input with spaces or `;`** must be rejected at run time, never reach apt → test in Task 2.
3. **`ufw` port from `${TIMEOPS_INPUT_SSH_PORT:-$TIMEOPS_SSH_PORT}` with no input given** must use the SSH port → test in Task 1 (expander) and Task 3 (base profile).
4. **Plan on a fresh machine** (ufw not installed yet, file missing) must report "would change", never fail → tests in Task 2.
5. **A retried step** must not double-log as failed, and must stop retrying on cancellation → test in Task 1.

---

### Task 1: Module framework, expander, parser keywords, engine, `shell` module

**Files:**
- Create: `backend/Src/TimeOps.Provisioning/Modules/IModule.cs`, `ModuleArgs.cs`, `ModuleCatalog.cs`,
  `ValueExpander.cs`, `ShellModule.cs`
- Modify: `backend/Src/TimeOps.Provisioning/Profiles/Profile.cs` (`ProfileStep`), `Profiles/ProfileParser.cs`,
  `Engine/ProvisionEngine.cs`
- Test: `backend/Tests/TimeOps.Provisioning.Tests/ModuleParserTests.cs`, `ValueExpanderTests.cs`,
  `ShellModuleTests.cs`, `FakeModuleShell.cs`, existing `ProvisionEngineTests.cs` (new cases)

**Interfaces (Produces):**
- `public sealed record ModuleResult(bool Changed, string? Diff = null, string? Output = null, bool WouldRun = false)`
  — `WouldRun`: plan cannot predict (engine maps to `Skipped` "would run (plan)").
- `public sealed class ModuleFailedException(string message) : Exception(message)`
- `public interface IModuleShell { Task<(int Exit, string StdOut)> RunAsync(string phase, string script, IReadOnlyDictionary<string, string> env, CancellationToken ct); }`
- `public interface IModule { string Name { get; } object ParseArgs(ModuleArgs args); Task<ModuleResult> ExecuteAsync(object args, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct); }`
  — `expand` = `ValueExpander` bound to the step environment; modules expand string args at run time, then validate.
- `ModuleArgs` (wraps `IReadOnlyDictionary<string, object?>`, source + path): `string RequiredString(name)`,
  `string? OptionalString(name)`, `IReadOnlyList<string> StringOrList(name)`, `bool Bool(name, bool fallback)`,
  `string OneOf(name, IReadOnlyList<string> allowed, string fallback)`, `void RejectUnknown(params string[] known)`,
  `ProfileFormatException Error(name, message)`. Scalars from YAML arrive as strings (ints/bools accepted as strings).
- `ModuleCatalog.Find(string name) → IModule?`; `ModuleCatalog.Names`.
- `ValueExpander.Expand(string text, IReadOnlyDictionary<string, string> env) → string`: expands only
  `$TIMEOPS_[A-Z0-9_]+`, `${TIMEOPS_…}`, `${TIMEOPS_…:-fallback}` (fallback expanded recursively); `$$TIMEOPS_` → `$TIMEOPS_`;
  unknown TIMEOPS name → ""; everything else literal.
- `ProfileStep` gains `ModuleCall? Module`, `bool ChangedWhenFalse`, `int Retries`, `int DelaySeconds`;
  `public sealed record ModuleCall(IModule Module, object Args)`.
- Engine constants: `ModuleMarkerFormat = "# timeops-module: {0} {1}"`, `ModuleEnvPrefix = "TIMEOPS_MODULE_"`.
- `ShellModule` (`"shell"`): args `cmd` (required, never expanded), `creates`, `removes` (expanded, absolute paths).
  Phases `test` (script `[ -e "$TIMEOPS_MODULE_PATH" ]`) and `run` (script = cmd). Output = stdout of `run`.

- [ ] **Step 1: Write failing tests**
  - `ValueExpanderTests`: `Expand("$TIMEOPS_INPUT_A-x", {A:"1"}) == "1-x"`; `${TIMEOPS_INPUT_P:-$TIMEOPS_SSH_PORT}` with
    only `TIMEOPS_SSH_PORT=2222` → `"2222"`; `"$HOME $$ ${PATH}"` unchanged; `"$$TIMEOPS_X"` → `"$TIMEOPS_X"`;
    unknown `$TIMEOPS_NOPE` → `""`.
  - `ModuleParserTests`: module + `check` → error `spec.steps[0] cannot combine module with check/run`; two modules
    in one step → error; unknown module `nope` → `spec.steps[0].module 'nope' is not a module`; unknown arg
    (`shell: { cmd: x, foo: 1 }`) → error naming `spec.steps[0].module.shell.foo`; `retries: 101` → error;
    `delaySeconds: 0` → error; valid `changedWhen: false` parses (`ChangedWhenFalse == true`).
  - `ShellModuleTests` (with `FakeModuleShell` answering by `(module, phase)`): `creates` exists → not changed,
    no `run` phase; `removes` missing → not changed; plain cmd → changed + Output; plan without creates → `WouldRun`;
    plan with `creates` missing → `Changed` + `Diff == "would run: <cmd first line>"`; `cmd` containing
    `$TIMEOPS_INPUT_X` is passed **unexpanded**.
  - `ProvisionEngineTests` (new): `ModuleStep_ChangedWhenFalse_ReportsOk`; `ShellStep_ChangedWhenFalse_ReportsOk`;
    `Retries_FailedStepRetriedThenSucceeds_IsChangedAndLogsRetry` (log line contains `retrying (1/2)`);
    `Retries_NotUsedInPlan`; `Retries_CancelledDuringDelay_Stops`; `ModuleScript_StartsWithMarker`
    (decoded script first line `# timeops-module: shell run`).
- [ ] **Step 2:** `~/.dotnet/dotnet test --project Tests/TimeOps.Provisioning.Tests` → compile failure.
- [ ] **Step 3:** Implement. Parser: `StepDoc.Module` (`Dictionary<string, Dictionary<string, object?>?>?`),
  `ChangedWhen` (bool?), `Retries` (int?, 0–100), `DelaySeconds` (int?, 1–300, default 5). Engine: module branch
  builds an adapter `IModuleShell` over `ExecuteAsync` (prepend marker; merge step env + module env); maps
  `ModuleResult` → `Ok` (not changed or `ChangedWhenFalse`) / `Changed` (message = diff) / `Skipped`
  (`would change: <diff>` or `would run (plan)`); `ModuleFailedException` → `Failed` (message); output → `Capture`.
  Retry loop around `RunStepAsync` for apply only: on `Failed` with attempts left, log
  `retrying (n/N) in {delay}s: {message}` and `Task.Delay(delay, ct)`.
- [ ] **Step 4:** Provisioning tests pass; full backend suite green (known failure only).

### Task 2: `package`, `copy`, `ufw` modules

**Files:**
- Create: `backend/Src/TimeOps.Provisioning/Modules/PackageModule.cs`, `CopyModule.cs`, `UfwModule.cs`
- Modify: `Modules/ModuleCatalog.cs`
- Test: `backend/Tests/TimeOps.Provisioning.Tests/PackageModuleTests.cs`, `CopyModuleTests.cs`, `UfwModuleTests.cs`

**Interfaces (Produces) — read-phase output contracts (the integration fake in Task 3 implements them):**
- `package`: args `name` (string|list, regex `^[a-z0-9][a-z0-9+.-]*$` after expansion), `state` `present|absent`
  (default present), `update_cache` (bool). Env `TIMEOPS_MODULE_NAMES` (space-joined). Phases: `read` → one line per
  name `<name> installed|missing`; `update` (`apt-get update -q`); `apply` (`apt-get install|remove -y -q --`,
  `DEBIAN_FRONTEND=noninteractive`). Diff `install: a, b` / `remove: a`. `update_cache` alone never makes `changed`.
- `copy`: args `content` (required, ≤ 65536 chars after expansion), `dest` (absolute path, no `..`), `mode`
  (`^0?[0-7]{3}$`, optional). Env `TIMEOPS_MODULE_DEST`, `TIMEOPS_MODULE_CONTENT`, `TIMEOPS_MODULE_MODE`. Phases:
  `read` → `missing` or `<sha256hex> <mode3>`; `apply` (printf content to `mktemp` in the dest dir, chmod, `mv -f`).
  Diff `create <dest>` / `update <dest> (content)` / `update <dest> (mode)` / `(content, mode)` — never the content.
- `ufw`: args either (`rule` `allow|deny|reject|limit`, `port` `^\d{1,5}(:\d{1,5})?$` 1–65535, `proto`
  `tcp|udp|any` default `any`) or `state` `enabled|disabled` (exactly one form). Env `TIMEOPS_MODULE_RULE`,
  `TIMEOPS_MODULE_PORT`, `TIMEOPS_MODULE_PROTO`. Phases: `read` → first line `status=active|inactive|missing`, then
  the `ufw show added` lines (`ufw allow 22/tcp`); `apply` (`ufw <rule> <port>[/proto]` or `ufw --force enable` /
  `ufw disable`). Diff `ufw allow 6443/tcp` / `enable firewall`. Missing ufw: apply → `ModuleFailedException("ufw is
  not installed")`; plan → `Changed` with diff.

- [ ] **Step 1: Write failing tests** (all with `FakeModuleShell`):
  - Package: all installed → not changed, no `apply`; one missing → `apply` env `NAMES == "ufw"`, diff
    `install: ufw`; still missing after apply → `ModuleFailedException`; plan → diff, no `apply`; name
    `"$TIMEOPS_INPUT_P"` expanding to `"curl; rm -rf /"` → `ModuleFailedException` before any phase; `absent` with
    installed → `remove: x`.
  - Copy: missing → `create /tmp/f`; same sha+mode → not changed; content differs → `update /tmp/f (content)`; mode
    differs → `(mode)`; content `"$HOME $(id) 'q' \"d\" tiếng\n"` → env `CONTENT` equals it exactly (only TIMEOPS refs
    expand); relative `dest` → parse error; plan on missing file → `Changed`, no `apply`; diff never contains content.
  - Ufw: rule present in `show added` → not changed; absent → `apply`, diff `ufw allow 6443/tcp`; `state: enabled`
    while inactive → `enable firewall`; `status=missing` apply → fails "ufw is not installed"; plan with missing →
    `Changed`; both `rule` and `state` → parse error; port `70000` → error.
- [ ] **Step 2:** Run → compile failure.
- [ ] **Step 3:** Implement the three modules; register in `ModuleCatalog`.
- [ ] **Step 4:** Provisioning tests pass; full backend suite green (known failure only).

### Task 3: Rewrite built-in profiles; integration fake machine

**Files:**
- Modify: `backend/Src/TimeOps.Provisioning/Data/Profiles/hello.yaml`, `base.yaml`, `k3s-server.yaml`
- Modify: `backend/Tests/TimeOps.IntegrationTests/Infrastructure/Fakes/FakeSshConnector.cs`
- Modify: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/RunTest/RunTests.cs`
- Test: `backend/Tests/TimeOps.Provisioning.Tests/BuiltInProfileTests.cs` (new)

**Interfaces:**
- Consumes: marker + read-phase contracts from Tasks 1–2.
- Produces (fake): `FakeSshConnector` parses `# timeops-module: <m> <phase>` + `TIMEOPS_MODULE_*` exports (base64 in
  the script) and answers from a per-host `FakeMachine` (`Files: path → (content, mode)`, `Packages`, `UfwRules`,
  `UfwStatus`); `shell` marker → strip marker, use `ProfileRunner`. `FailModulePhase(host, module, phase)` makes the
  next matching phase exit 1. `ModulePhases` (queue of `(Host, Module, Phase)`) for assertions.

- [ ] **Step 1: Write failing tests:** `BuiltInProfileTests.Hello_UsesCopyAndShellModules`,
  `Base_UsesPackageAndUfwModules`, `K3sServer_WaitStepRetries60Every5s` (parse the embedded profiles from
  `ProfileCatalog`, assert step modules/keys). Update `RunTests`: `Run_FailingStep_FailsTheRunAndStops` uses
  `api.Ssh.FailModulePhase(host, "copy", "apply")`; `CheckMode_NeverRunsChangingCommands` asserts no `(host, "copy",
  "apply")` in `ModulePhases` and the marker step is `skipped` with message starting `would change: create /tmp/timeops-hello`.
- [ ] **Step 2:** Run → failures (profiles still shell).
- [ ] **Step 3:** Rewrite profiles as in the spec ("Profiles rewritten"; `changedWhen: false` is step-level;
  `hello` content `"$TIMEOPS_INPUT_MESSAGE\n"`, dest `/tmp/timeops-hello`, mode `"0644"`). Implement the fake machine.
- [ ] **Step 4:** All backend tests green (known failure only).

### Task 4: Plan-first run UI

**Files:**
- Modify: `frontend/src/components/runs/provision-dialog.tsx` (props `initialProfile?: string`,
  `initialInputs?: Record<string, string>`; buttons: primary **Plan** (`ScanSearch`), outline **Apply now**; footer
  "Plan shows what would change; nothing changes on the server.")
- Modify: `frontend/src/routes/_app/runs/$runId.tsx`

**Interfaces:**
- Consumes: `useStartRun`, `useGetServerById`, `RunResponse.inputs` (sensitive values are `"****"`).
- Produces: `MASKED = "****"`.

- [ ] **Step 1:** Dialog prefill + button order.
- [ ] **Step 2:** Run page: when `run.checkMode && run.status === "succeeded"`, button **Apply this plan** (`Play`):
  if no input value is `MASKED`, start apply directly (same profile, inputs, `checkMode: false`) and navigate to the
  new run; otherwise open `ProvisionDialog` with `initialProfile` and inputs minus masked ones. Under the steps on a
  plan run: "Plan is not a guarantee: the server can change before you apply. Steps marked “would run” cannot be
  predicted."
- [ ] **Step 3:** `pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"` pass.

### Task 5: Documentation and review

**Files:** `docs/provisioning.md` (module reference: args, phases, diffs; step keys `changedWhen`, `retries`,
`delaySeconds`; value expansion rules; porting table update; built-in profiles), `docs/roadmap.md` 5.9 (part A done),
`.claude/rules/provisioning.md` (marker line, `TIMEOPS_MODULE_*`, five phases), `docs/api/runs.md` (plan messages
`would change: …`), `docs/ui.md` (plan-first dialog, Apply this plan), spec status → implemented.

- [ ] **Step 1:** Update the files.
- [ ] **Step 2:** `convention-reviewer` on the change; fix findings.
- [ ] **Step 3:** Full backend + frontend checks green.
