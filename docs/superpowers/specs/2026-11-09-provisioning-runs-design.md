# Provisioning runs: YAML profiles, step engine, jobs, SignalR logs

Date: 2026-11-09. Status: requested by the user ("plan signalR, phần provisioning … làm theo file yaml … plan rồi
code native, tôi sẽ review sau"). Builds on `docs/roadmap.md` §5 and `.claude/rules/{provisioning,jobs}.md`.
Every decision below not taken from those documents is marked **(call)** for review.

## Intent

Apply a YAML **profile** (idempotent steps) to a saved server over SSH, as a **run** that survives restarts, with
step results and a live log streamed to the UI through SignalR. First slice of roadmap §5.8; clusters and
multi-server playbooks come later.

## Scope (this round)

- `TimeOps.Provisioning`: profile model + strict YAML parser, embedded built-in profiles, step engine
  (check → run → re-check, outputs, sensitive masking, `become`, `verifyConnectivity`, check mode, timeouts,
  cancellation), streaming command output, `IProvisionReporter`.
- Built-in profiles: `hello` (harmless diagnostic: writes `/tmp/timeops-hello`), `base` (packages + firewall
  allows SSH; Ubuntu/Debian), `k3s-server` (pinned version, node token as sensitive output) **(call: `base` and
  `k3s-server` are written to the roadmap's rules but only `hello` is verified end to end here; the test SSH
  container cannot run apt/k3s)**.
- Runs: one profile on one server **(call: no cluster/playbook yet; `provision_runs.cluster_id` stays for later)**;
  DB is the source of truth, owner + lease, in-memory queue only wakes the worker, interrupted = expired lease,
  never re-run automatically, one active run per server, cancel.
- SignalR `/hubs/runs`: subscribe to a run, live log lines with sequence numbers, step and status events; replay
  = REST chunks + unflushed buffer above the client's last sequence.
- UI: "Provision" on the server detail (profile, inputs, Plan / Apply), Runs list on real data, run detail page
  with steps and an xterm log following the stream **(call: the bottom dock stays as is; the run page hosts the
  log)**.

## Non-goals

Clusters, playbooks across servers, `upload` steps, sudo with a password (only root or NOPASSWD sudo), user
profiles from disk, retention of runs, kubeconfig fetch, CLI.

## Design

### Profiles (YAML)

```yaml
apiVersion: timeops/v1
kind: Profile
metadata: { name: hello, description: … }
spec:
  supports: { os: [ubuntu, debian, alpine], arch: [amd64, arm64] }   # optional; empty = any Linux
  inputs:
    message: { type: string, required: false, default: "hello", description: … }
    token:   { type: string, required: true, sensitive: true }
  steps:
    - name: Write marker
      key: write-marker                # optional; default = slug of name
      check: test -f /tmp/timeops-hello
      run: printf '%s\n' "$TIMEOPS_INPUT_MESSAGE" > /tmp/timeops-hello
      become: false
      output: marker                   # stdout of `run` (or of `check` for read-only steps) → TIMEOPS_OUTPUT_MARKER
      sensitive: false
      verifyConnectivity: false
      timeoutSeconds: 300
```

- Strict: unknown keys, wrong types, missing `name`/`run`|`check`, duplicate step keys, unsupported
  `apiVersion`/`kind`, undeclared inputs at run time → errors naming the file and path. Built-ins are embedded
  resources and parsed at startup (a broken one fails startup).
- Input types: `string`, `bool`, `int` (validated). Values reach commands only as environment variables
  `TIMEOPS_INPUT_<NAME>`; each value travels **base64-encoded** inside the script (`$(echo <b64> | base64 -d)`),
  so no character of a value is ever parsed by the shell **(call: SSH `env` requests are refused by default sshd
  configs; base64 keeps the rule "never by string concatenation" in spirit and in effect)**.
- Step semantics: `check` exit 0 → `ok` (skipped run). Else `run`, then `check` again must pass → `changed`, or
  `failed`. Step without `check` → always runs, `changed` (or `ok` when it only produces an `output`, i.e. no
  `run`). Check mode: only `check`s run; a failing check → `would change` (`skipped` with message), no `run`.
- `become: true`: script runs under `sudo -n sh` unless the SSH user is root. Password sudo: later.
- Sensitive: values of sensitive inputs/outputs are masked (`****`) in every log line, step message and error.

### Runs and jobs

- Tables (subset of `docs/database.md`): `provision_runs`, `provision_run_steps`, `provision_run_logs` (chunks).
  `provision_run_servers` is not created yet **(call: single-server runs keep the server snapshot on the run)**.
- `POST …/servers/{id}/runs { profile, inputs, checkMode }` inserts `queued` (validates profile, inputs, supported
  OS from the server's facts, one active run per server via a partial unique index → 409) and wakes the worker.
- `RunWorker` (BackgroundService): on start marks `running` rows with an expired lease `interrupted`, re-enqueues
  `queued` oldest first; executes up to `Provisioning:MaxConcurrentRuns` (default 2) runs, each in its own scope;
  claims with a compare-and-swap (`queued` → `running` + owner + lease), renews the lease every 30 s (lease 2 min).
- Cancel: queued → `cancelled` at once (compare-and-swap); running → the run's token is cancelled, which **stops the
  current command** (SSH.NET signals it) **(call, changed after review: a hung command must be stoppable; the step is
  recorded `failed` "Cancelled by a user")**. Api shutdown or a lost lease → `interrupted`.
- Scripts travel on stdin into a private temp file (`umask 077`, removed afterwards), never on the command line
  (review: `/proc/<pid>/cmdline` would expose base64-encoded secrets).
- Logs: reporter assigns a per-run sequence to each line, masks it, pushes it to SignalR immediately, flushes a
  chunk every 1 s / 64 KB / step end; per-run log cap 20 MB (`log_truncated`).

### SignalR

- Hub `/hubs/runs` (signed-in users; same cookie). `Subscribe(workspaceId, runId, afterSeq)` checks the run is in
  the workspace, joins group `run:{id}` and returns unflushed lines with `seq > afterSeq`. Server events:
  `RunLog { runId, seq, stepId, text }`, `RunStep { runId, step }`, `RunStatus { runId, run }`.
- Client: load run + `GET …/runs/{id}/logs?afterSeq=` (REST), then subscribe with the last seq, drop duplicates;
  on reconnect, reload and resubscribe.

### API

| Method | Route | Result |
|---|---|---|
| GET | `/api/v1/profiles` | built-in profiles (name, description, supports, inputs) |
| POST | `/api/v1/workspaces/{ws}/servers/{id}/runs` | `RunResponse` (queued) |
| GET | `/api/v1/workspaces/{ws}/runs` | latest runs (newest first, 100) |
| GET | `/api/v1/workspaces/{ws}/runs/{runId}` | `RunDetailResponse` (run + steps) |
| GET | `/api/v1/workspaces/{ws}/runs/{runId}/logs?afterSeq=` | `RunLogLine[]` (stored chunks, split to lines) |
| POST | `/api/v1/workspaces/{ws}/runs/{runId}/cancel` | `RunResponse` |

Errors: `RUN_NOT_FOUND` 404, `RUN_SERVER_BUSY` 409, `RUN_PROFILE_NOT_FOUND` 404, `RUN_INPUT_INVALID` 400
(validation-shaped, `details["inputs.<name>"]`), `RUN_UNSUPPORTED_SERVER` 400, `RUN_NOT_CANCELLABLE` 409.

## Tests

Engine unit tests with a scripted fake shell (all step outcomes, check mode, outputs, masking, become, input
encoding with hostile values, unsupported OS, verifyConnectivity failure, cancellation, strict parser errors,
built-ins parse). Integration tests through HTTP with the fake SSH connector (queue → execute → steps/logs,
server busy, cancel, interrupted on start, masking in stored logs, SignalR subscription receives events). Manual:
`hello` against the Docker openssh-server through the UI.
