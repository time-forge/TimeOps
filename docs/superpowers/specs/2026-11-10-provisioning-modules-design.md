# Provisioning modules (Ansible-style) and plan-first runs

Date: 2026-11-10. Status: approved in conversation ("ok duyệt tất cả. bạn làm luôn nhé"); implemented 2026-11-10. Builder decisions while implementing: `copy` content travels base64; `ufw` env is `TIMEOPS_MODULE_RULE` + `TIMEOPS_MODULE_TARGET`; `package` apply reads `TIMEOPS_MODULE_STATE`. Roadmap 5.9, part A
(modules in the engine). Part B (user-written profiles: storage, editor, permissions) is a later, separate project.

## Intent

Built-in profiles today are shell `check`/`run` pairs, with fragile checks (`ufw status | grep …`) and hand-written
retry loops. Users will later write their own profiles "like Ansible"; to make porting an Ansible role quick, the
engine gets **modules with Ansible's names and parameters**, idempotent by themselves (no `check`). This first part
makes the three built-in profiles use modules and makes plan the default way to start a run in the UI.

## Goals

- Module steps in profile YAML: `module: { <name>: { <args> } }`, mixed freely with shell `check`/`run` steps.
- Modules: `package` (apt), `ufw`, `copy`, `shell` — enough to rewrite `hello`, `base` and `k3s-server`.
- Step-level `retries` + `delaySeconds` (Ansible `retries`/`delay` with `until: result is succeeded`).
- Plan shows **what would change** per module step (diff text, e.g. `install: ufw`).
- UI: Plan is the primary action of "Run a profile"; a finished plan offers **Apply** with the same profile and inputs.
- Docs: module reference in `docs/provisioning.md`; roadmap 5.9 updated.

## Non-goals

- User-written profiles (storage, editor, lint, permissions) — part B.
- Reading Ansible YAML, Jinja2, `when:`, `loop:`, handlers, `until:` expressions, `changed_when` expressions (only
  the boolean `changed_when: false`).
- Distros other than Ubuntu/Debian (`package` is apt only); `get_url`, `systemd`, `template`, `slurp`, `lineinfile`,
  `user` (added when a profile needs them).
- DB schema changes (none needed).

## Anti-goals

- A module value (package name, path, port, file content) reaching a remote command by string concatenation: values
  go through environment variables, as inputs do today.
- A module that reports `ok` when the machine is not in the desired state, or `changed` without re-verifying.
- Plan changing anything on the machine.
- Sensitive values (inputs, `copy` content marked sensitive) in logs, diffs or step messages.

## Decisions (from the conversation unless marked "builder's call")

| Topic | Decision |
|---|---|
| Format | TimeOps's own (`kind: Profile`); never parses Ansible YAML |
| Module names/params | Mirror Ansible (`ansible.builtin.package`/`apt`, `community.general.ufw`, `ansible.builtin.copy`, `ansible.builtin.shell`) so a role ports by copying tasks |
| Module code | One C# class per module in `TimeOps.Provisioning/Modules/`, agentless (fixed shell scripts underneath), five phases: read state → compare → plan returns diff → apply → re-read and verify |
| Who picks | The profile author, per step; the person running only gives inputs |
| Plan in UI | Plan is optional in the Api (as Ansible `--check`), but the UI's primary button is **Plan**; a finished, successful plan run shows **Apply this plan**; a secondary **Apply now** stays in the dialog |
| Plan limits shown | The plan page says plan is not a guarantee (the machine can change before apply) and shell steps without `check` only say "would run" |
| Ansible check | Ansible does not pre-check a whole playbook; neither does TimeOps: each step checks itself during apply |

### Builder's calls

| Topic | Call |
|---|---|
| Value references in module args | String args may use `$TIMEOPS_X`, `${TIMEOPS_X}` and `${TIMEOPS_X:-<fallback>}` (fallback may itself be `$TIMEOPS_Y`); the **engine** expands them (not a shell), then the module validates the result at run time. Only names starting with `TIMEOPS_` are expanded: `$HOME`, `${PATH}`, `$$`… stay literal; `$$TIMEOPS_` writes a literal `$TIMEOPS_`. An unknown `TIMEOPS_` name expands to empty. **`shell.cmd` is never expanded** (the remote shell reads the environment, as today). Mirrors the `{{ var }}` → `$TIMEOPS_INPUT_VAR` porting rule |
| `shell` vs `command` | Only `shell` (it always runs through `sh`, so pipes work); `command` is not offered to avoid suggesting Ansible's no-shell semantics |
| `shell` args | `cmd` (required), `creates`, `removes` (paths: skip when present/absent). Stdout feeds `output:` |
| `changedWhen: false` | A **step-level** key (Ansible: a task keyword, not a module arg), for shell and module steps: a successful step reports `ok` instead of `changed` (read-only steps) |
| `shell` in plan | `creates`/`removes` decide → `ok`/`would change`; otherwise `skipped` "would run (plan)", like a shell step without `check` |
| `ufw` args | `rule: allow \| deny \| reject \| limit` + `port` (1–65535 or `a:b`) + `proto: tcp \| udp \| any` (default any); or `state: enabled \| disabled`. Rules read with `ufw show added` (works while inactive); state from `ufw status` |
| `ufw` missing | Fails ("ufw is not installed"), like Ansible; **in plan** it reports "would change" (an earlier step may install it). `k3s-server`'s firewall step stays shell because it must be a no-op without ufw |
| `package` args | `name` (string or list; `^[a-z0-9][a-z0-9+.-]*$`), `state: present \| absent` (default present), `update_cache` (bool). Reads with `dpkg-query`, applies with `apt-get` non-interactive |
| `copy` args | `content` (required), `dest` (absolute path), `mode` (octal string, e.g. `"0644"`, optional). Compares sha256 + mode; writes to a temp file in the same directory, then `mv`. Diff names the path only (never the content). Content travels base64 in an env var |
| Module output | Each module's commands log their output like shell steps (masked); `sensitive: true` hides it |
| `become`, `timeoutSeconds`, `verifyConnectivity`, `sensitive`, `output` | Apply to module steps exactly as to shell steps (`output` = the module's output: `shell` stdout; others none) |
| `retries` / `delaySeconds` | 0–100 / 1–300 (default 5); retry a **failed** step (shell or module) during apply only, logging "retrying (n/N) in Ns"; plan never retries |
| Step message for diffs | Plan: `would change: <diff>`; apply: `<diff>` on `changed`. Stored in `provision_run_steps.message` (no schema change) |
| Apply from a plan | Uses the plan run's profile and inputs; if the profile has sensitive inputs (stored as `****`) the dialog opens prefilled and asks for those again |

## Design

### Engine (`TimeOps.Provisioning`)

- `Modules/IModule.cs`: `IModule { string Name; object ParseArgs(ModuleArgs args); Task<ModuleResult>
  ExecuteAsync(object args, IModuleShell shell, bool checkMode, CancellationToken ct); }`,
  `ModuleResult(bool Changed, string? Diff, string? Output, bool Skipped = false)`, `ModuleFailedException(message)`,
  `IModuleShell.RunAsync(string script, IReadOnlyDictionary<string,string> env, CancellationToken ct) → (Exit, StdOut)`.
- `Modules/ModuleArgs.cs`: typed accessors over the YAML map (`String`, `StringOrList`, `Bool`, `Int`, `OneOf`,
  unknown-key check) that throw `ProfileFormatException` with file + path.
- `Modules/ModuleCatalog.cs`: static name → module map.
- `Modules/ValueExpander.cs`: expands `$NAME`, `${NAME}`, `${NAME:-fallback}` from the step environment (engine side).
- Parser: `StepDoc.ChangedWhen` (bool?, only `false` meaningful); `StepDoc.Module` (`Dictionary<string, object?>`), exactly one module per step, mutually exclusive with
  `check`/`run`; args parsed at load time (strict). `retries`, `delaySeconds` on every step.
- `ProfileStep` gains `ModuleCall? Module` (`Name`, `IModule`, parsed args, raw string args for expansion) and
  `Retries`, `DelaySeconds`.
- Engine: `RunStepAsync` branches on `Module`; module steps run through an `IModuleShell` built on the existing
  `ExecuteAsync` (same become/timeout/env/masking/logging). Retry loop wraps both kinds.

### Profiles rewritten

- `hello`: marker file → `copy` (`content: "$TIMEOPS_INPUT_MESSAGE\n"`, `dest: /tmp/timeops-hello`); read uptime →
  `shell` with `changed_when: false` + `output`; the two echo steps → `shell` with `changed_when: false`.
- `base`: packages → `package` (`update_cache: true`); SSH rule → `ufw` (`port: "${TIMEOPS_INPUT_SSH_PORT:-$TIMEOPS_SSH_PORT}"`,
  `proto: tcp`); enable → `ufw` `state: enabled` + `verifyConnectivity`.
- `k3s-server`: firewall step stays shell (no-op without ufw); install stays shell `check`/`run`; wait for Ready →
  `shell` `cmd: k3s kubectl get nodes | grep -q " Ready"` with `retries: 60`, `delaySeconds: 5`, `changed_when: false`;
  read token → `shell` `changed_when: false`, `output`, `sensitive`.

### Frontend

- `provision-dialog.tsx`: primary button **Plan**, secondary **Apply now**; footer text explains plan.
- `runs/$runId.tsx`: on a finished, successful plan run, **Apply this plan** button: starts an apply with the same
  profile and inputs; when an input is `****` (sensitive), opens the provision dialog prefilled (profile + non-sensitive
  values) instead. A short note under the steps: plan is not a guarantee; "would run" steps cannot be predicted.
- Step messages already render (`would change: install: ufw`).

### Tests

- `TimeOps.Provisioning.Tests`: per module with a scripted fake shell (state → ok / changed / plan diff / failure /
  re-verify failure); parser (module + args errors, module with `check`, unknown module, unknown arg); expander;
  retries; built-in profiles still parse.
- Integration: run tests keep their **behaviour**; assertions that match literal script text are updated. Every module
  script starts with a marker line `# timeops-module: <name> <phase>`; `FakeSshConnector` keeps a small per-host fake
  machine (files with mode, installed packages, ufw rules/state) and answers marked scripts from it, reading the module's
  `TIMEOPS_MODULE_*` exports; unmarked scripts keep today's `ProfileRunner`. Module correctness is covered by unit tests.

### Docs

`docs/provisioning.md` (module reference + porting table), `docs/roadmap.md` 5.9 (part A done), `.claude/rules/
provisioning.md`, `docs/api/runs.md` (plan diff in step messages), `docs/ui.md` (plan-first dialog).
