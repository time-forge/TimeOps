# Provisioning engine

How TimeOps brings a server to a known state over SSH: concepts (compared with Ansible), the profile YAML format,
and how a step runs. Plan and phases: `docs/roadmap.md` section 5. Rules for code in the engine:
`.claude/rules/provisioning.md`. Runs API: `docs/api/runs.md`.

Code: `backend/Src/TimeOps.Provisioning/` — `Profiles/` (model, strict parser, catalog), `Engine/ProvisionEngine.cs`
(step loop), `Facts/`, `Ssh/`; built-in profiles in `Data/Profiles/*.yaml`.

## Concepts compared with Ansible

TimeOps is agentless configuration management over SSH, like Ansible, but with its own small engine (no Python, no
module library). Status: ✅ implemented, — not built yet.

| Ansible | TimeOps | In the code | Status |
|---|---|---|---|
| Module (`apt`, `copy`, `helm`, …) | *none* | Every step is shell: `check` + `run` | ✅ (`upload` planned) |
| Task | **Step** | `ProfileStep`, one idempotent action | ✅ |
| Role | **Profile** | `Data/Profiles/base.yaml`, `k3s-server.yaml`, `hello.yaml`: steps for **one machine** | ✅ |
| Play (hosts + roles) | one entry of a playbook | | — |
| Playbook | **Playbook** | profiles across machines in order (roadmap 5.7, multi-node) | — |
| Inventory | `servers` table (+ `cluster.yaml` later) | servers with their facts and pinned host key; clusters and roles later | ✅ servers, — `cluster.yaml` |
| `vars` / `group_vars` / `-e` | **Inputs** | `ProfileInput` (`string`/`int`/`bool`, required, default, sensitive); reach commands as `$TIMEOPS_INPUT_<NAME>` | ✅ |
| Jinja2 `{{ var }}` | *none, on purpose* | values travel base64-encoded and are exported as environment variables; never spliced into a command | ✅ |
| `register:` | `output:` | trimmed stdout becomes `$TIMEOPS_OUTPUT_<NAME>` for **later steps on the same machine** (e.g. `node_token`); passing it to other machines needs playbooks | ✅ same machine |
| `no_log: true` | `sensitive: true` | step output never logged (`****`); captured value and sensitive inputs masked everywhere | ✅ |
| `become: true` | `become: true` | `sudo -n sh` (no password prompt); skipped when the SSH user is `root` | ✅ |
| `changed_when` / `creates:` | `check:` | exit 0 = already in the desired state, `run` is skipped | ✅ |
| `ok` / `changed` / `failed` / `skipped` | same | `StepStatus`; `unreachable` is a connection failure (`failed` with the SSH message) | ✅ |
| `gather_facts` (`setup`) | **Facts** | `Facts/FactsCollector.cs` (OS, arch, CPU, memory, disks, k3s/Docker) | ✅ |
| `--check` (dry-run) | **Plan** | `checkMode: true` on `POST …/runs` (CLI `--check` later) | ✅ |
| `wait_for_connection` | `verifyConnectivity: true` | after the step, a **new** SSH connection must succeed | ✅ |
| `known_hosts` / `host_key_checking` | pinned fingerprint | `ISshConnector` refuses a changed host key | ✅ |
| `handlers` / `notify` | *none* | not needed yet | — |
| One `ansible-playbook` run | **Run** (`ProvisionRun`) | stored in the database with owner + lease and per-step results and log chunks | ✅ |
| Ansible Vault | `ISecretProtector` | encrypts SSH keys and passwords | ✅ |
| Galaxy / collections | built-in profiles | embedded resources in `Data/Profiles/` | ✅ |
| AWX / Ansible Tower | **TimeOps platform** (Api + React) | runs page, live log, server terminal | ✅ |
| *none* | **Desired state** (`cluster.yaml` + `cluster apply`) | idea from Terraform: compare the spec with the observed state, then apply | — |

Two main differences: inputs are **never templated** into commands (environment variables only, so no value is
ever parsed by the remote shell), and there is **no module library** — a step is a `check` and a `run`, which keeps
profiles readable shell but means every idempotency check is written by hand.

## Profile format (`timeops/v1`)

```yaml
apiVersion: timeops/v1
kind: Profile
metadata:
  name: hello                     # required; the profile's id
  description: Writes a marker file in /tmp and reads the machine's uptime.
spec:
  supports:                       # optional; empty = any
    os: [ubuntu, debian]          # facts os_id
    arch: [amd64, arm64]          # normalized: x86_64 → amd64, aarch64 → arm64
  inputs:
    message:                      # lowercase letters, digits, '_'
      type: string                # string (default) | int | bool ("true"/"false")
      required: false
      default: hello from TimeOps
      sensitive: false            # masked as **** in logs, results and the stored run
      description: Text written to /tmp/timeops-hello
  steps:
    - name: Write marker file     # required
      key: write-marker-file      # optional; default = slug of the name; unique
      check: test -f /tmp/timeops-hello && grep -qxF -- "$TIMEOPS_INPUT_MESSAGE" /tmp/timeops-hello
      run: printf '%s\n' "$TIMEOPS_INPUT_MESSAGE" > /tmp/timeops-hello
      become: false               # run as root via sudo -n
      output: null                # name → $TIMEOPS_OUTPUT_<NAME> for later steps
      sensitive: false            # never log this step's output
      verifyConnectivity: false   # prove a new SSH connection works after the step
      timeoutSeconds: 600         # 1–3600; default Provisioning:DefaultStepTimeoutSeconds (600)
```

Parsing is strict: unknown keys, a wrong `apiVersion`/`kind`, a step without `check` and `run`, a duplicate step key,
an invalid input/output name or default, or no steps at all are errors naming the file and the path. A broken
built-in profile fails startup. Each profile gets a content hash (stored on the run as `profile_hash`).

Environment of every command: `TIMEOPS_INPUT_<NAME>` for each resolved input, `TIMEOPS_OUTPUT_<NAME>` for each output
captured so far, and `TIMEOPS_SSH_PORT` (the port TimeOps connects to, e.g. to keep it open in a firewall).

## How a step runs

```
check?  ── exit 0 ──▶ ok           (a check-only step with `output` captures check's stdout)
   │ non-zero / no check
   ▼
plan?   ── yes ─────▶ skipped      ("would change (plan)" / "would run (plan)")
   ▼
run     ── non-zero ▶ failed       ("`run` exited with N"; check-only step: "`check` failed and the step has no `run`")
   ▼
capture output
   ▼
check again (if any) ── non-zero ▶ failed ("`check` still fails after `run`")
   ▼
verifyConnectivity? ── new SSH connection fails ▶ failed
   ▼
changed
```

- The first `failed` step ends the run; later steps do not run.
- A step **without `check` always runs** and reports `changed`, so it must be read-only (e.g. it only produces an
  `output`). In plan mode it is `skipped`.
- Each command is a script sent on **stdin** into a private temp file (never on the command line): the exports, then
  the command as written. `become` runs it with `sudo -n sh`, otherwise `sh`.
- Every command has a timeout and honours cancellation (a cancelled run stops the current command).
- Before a run is queued, the profile's `supports` is checked against the server's facts (`RUN_UNSUPPORTED_SERVER`).

## Built-in profiles

| Profile | What it does |
|---|---|
| `hello` | Harmless diagnostic: writes `/tmp/timeops-hello`, reads uptime (checks inputs, outputs, check → run → re-check) |
| `base` | Base packages and firewall (ufw), keeping the SSH port open |
| `k3s-server` | Pinned k3s server, single node; reads the node token (`sensitive`) |

`base` and `k3s-server` are written but not yet verified on a real VM (roadmap 5.8).
