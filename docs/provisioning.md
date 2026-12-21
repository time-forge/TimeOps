# Provisioning engine

How TimeOps brings a server to a known state over SSH: concepts (with the usual configuration-management terms), the profile YAML format,
and how a step runs. Plan and phases: `docs/roadmap.md` section 5. Where the engine sits:
[architecture](developer-guide/architecture.md). Runs API: `docs/api/runs.md`.

Code: `backend/Src/TimeOps.Provisioning/` — `Profiles/` (model, strict parser, catalog), `Engine/ProvisionEngine.cs`
(step loop), `Facts/`, `Ssh/`; built-in profiles in `Data/Profiles/*.yaml`.

## Concepts

TimeOps is agentless configuration management over SSH with its own small engine (no Python, no module library).
The left column names the usual term in agentless configuration-management tools. Status: ✅ implemented, — not built yet.

| Usual term | TimeOps | In the code | Status |
|---|---|---|---|
| Module (`apt`, `copy`, `ufw`, `shell`, …) | **Module** (same name and args) | `Modules/`: `shell`, `package`, `copy`, `ufw`; a step is a module **or** shell `check` + `run` | ✅ 4 modules (more when needed) |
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
| `creates:` / `removes:` | `shell` module args | skip when the path exists / is gone | ✅ |
| `changed_when: false` | `changedWhen: false` (step key) | a read-only step reports `ok` instead of `changed` (only the boolean form) | ✅ |
| `retries` + `delay` (`until: … succeeded`) | `retries` + `delaySeconds` | a failed step is retried during apply (never in plan) | ✅ |
| *(shell idempotency by hand)* | `check:` | exit 0 = already in the desired state, `run` is skipped; re-checked after `run` | ✅ |
| `ok` / `changed` / `failed` / `skipped` | same | `StepStatus`; `unreachable` is a connection failure (`failed` with the SSH message) | ✅ |
| `gather_facts` (`setup`) | **Facts** | `Facts/FactsCollector.cs` (OS, arch, CPU, memory, disks, k3s/Docker) | ✅ |
| `--check` (dry-run) | **Plan** | `checkMode: true` on `POST …/runs` (CLI `--check` later) | ✅ |
| `wait_for_connection` | `verifyConnectivity: true` | after the step, a **new** SSH connection must succeed | ✅ |
| `known_hosts` / `host_key_checking` | pinned fingerprint | `ISshConnector` refuses a changed host key | ✅ |
| `handlers` / `notify` | *none* | not needed yet | — |
| One playbook run | **Run** (`ProvisionRun`) | stored in the database with owner + lease and per-step results and log chunks | ✅ |
| Encrypted vault files | `ISecretProtector` | encrypts SSH keys and passwords | ✅ |
| Shared role collections | built-in profiles | embedded resources in `Data/Profiles/` | ✅ |
| A web UI over the tool | **TimeOps platform** (Api + React) | runs page, live log, server terminal | ✅ |
| *none* | **Desired state** (`cluster.yaml` + `cluster apply`) | idea from infrastructure-as-code tools: compare the spec with the observed state, then apply | — |

Two main differences: inputs are **never templated** into commands (environment variables only, so no value is
ever parsed by the remote shell), and there is **no module library** — a step is a `check` and a `run`, which keeps
profiles readable; modules (`package`, `copy`, `ufw`, `shell`) remove most hand-written checks.

Two meanings of "check": the usual **check mode** (`--check`) is TimeOps's **plan**; TimeOps's `check:` is a shell
step's own state test.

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
      changedWhen: false          # optional; true success reports ok (read-only steps)
      retries: 0                  # 0–100; retry a failed step during apply
      delaySeconds: 5             # 1–300; wait between retries
    - name: Install base packages
      module:                     # instead of check/run: exactly one module
        package: { name: [curl, ufw], update_cache: true }
      become: true
```

Parsing is strict: unknown keys (also unknown module arguments), a wrong `apiVersion`/`kind`, a step with neither
`check`/`run` nor `module` (or with both), an unknown module, a duplicate step key,
an invalid input/output name or default, or no steps at all are errors naming the file and the path. A broken
built-in profile fails startup. Each profile gets a content hash (stored on the run as `profile_hash`).

Environment of every command: `TIMEOPS_INPUT_<NAME>` for each resolved input, `TIMEOPS_OUTPUT_<NAME>` for each output
captured so far, and `TIMEOPS_SSH_PORT` (the port TimeOps connects to, e.g. to keep it open in a firewall).

## How a step runs

```
check?  ── exit 0 ──▶ ok           (a check-only step with `output` captures check's stdout)
   │ non-zero / no check
   ▼
plan?   ── yes ─────▶ changed      ("would change (plan)"; `ok` with `changedWhen: false`) when a check failed,
   │                  skipped      ("would run (plan)") when there is no check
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
  `output`). In plan mode it is `skipped` ("would run"): its outcome
  cannot be predicted without running it. A step that would change is `changed` in plan mode, as in a check-mode dry run.
- Each command is a script sent on **stdin** into a private temp file (never on the command line): the exports, then
  the command as written. `become` runs it with `sudo -n sh`, otherwise `sh`.
- Every command has a timeout and honours cancellation (a cancelled run stops the current command).
- Before a run is queued, the profile's `supports` is checked against the server's facts (`RUN_UNSUPPORTED_SERVER`).

## Modules

A module step is idempotent by itself: it reads the machine's state, compares it with the arguments, and in plan
returns what would change; on apply it changes the machine and **re-reads to verify** (otherwise the step fails).
Names and arguments follow the common agentless module names, so an existing role ports by copying its tasks. Code: `backend/Src/TimeOps.Provisioning/Modules/`.

| Module | Arguments | Plan / step message |
|---|---|---|
| `shell` | `cmd` (required), `creates`, `removes` (absolute paths) | without `creates`/`removes`: `would run (plan)`; with one: `would change: run: <first line>` |
| `package` | `name` (string or list), `state: present \| absent` (default present), `update_cache`; apt waits up to 300 s for the dpkg lock | `install: ufw` / `remove: nano` |
| `copy` | `content` (≤ 65536 UTF-8 bytes), `dest` (absolute), `mode` (`"0644"`; omitted: keep the file's mode, **600** for a new file since it may hold a secret) | `create <dest>` / `update <dest> (content, mode)` — never the content |
| `helm` | `name` (`release_name`), `namespace` (`release_namespace`), `chart_ref` (`repo/chart`, `oci://…`, HTTPS URL or absolute path; required when present), `chart_repo_url`, `chart_version` (unset: latest, not compared), `state` (`release_state`) `present \| absent`, `values` (`release_values`, a mapping), `create_namespace`, `wait`, `atomic`, `timeout` (Go duration, default `5m0s`), `update_repo_cache`, `purge` (default true; false keeps history), `kubeconfig` (`kubeconfig_path`), `binary_path` | `install web (bitnami/nginx 15.0.0) in apps` / `upgrade web: chart 15.0.0 → 16.1.0, values changed, status failed` / `uninstall web from apps` — never the values |
| `helm_repository` | `name` (`repo_name`), `url` (`repo_url`), `state` (`repo_state`) `present \| absent`, `force_update` (`force`), `binary_path` | `add repo jetstack (https://…)` / `update repo jetstack: old → new` / `remove repo jetstack` |
| `ufw` | `rule: allow \| deny \| reject \| limit` + `port` (1–65535 or `a:b`) + `proto: tcp \| udp \| any` (+ `delete: true` to remove it); **or** `state: enabled \| disabled` | `ufw allow 6443/tcp` / `ufw delete allow 6443/tcp` / `enable firewall`; without ufw: fails on apply, "would change" in plan; `delete` without ufw is `ok` |

- Step keys work the same for module steps: `become`, `timeoutSeconds`, `sensitive`, `output` (`shell` stdout),
  `verifyConnectivity`, `changedWhen`, `retries`, `delaySeconds`.
- **Values in arguments:** `$TIMEOPS_X`, `${TIMEOPS_X}` and `${TIMEOPS_X:-fallback}` (e.g.
  `${TIMEOPS_INPUT_SSH_PORT:-$TIMEOPS_SSH_PORT}`) are expanded by the engine, not by a shell, then validated (package
  names, ports, paths). Only `TIMEOPS_` names are expanded: `$HOME`, `$(…)`, `$$` stay literal; `$$TIMEOPS_` writes a
  literal `$TIMEOPS_`. `shell.cmd` is never expanded: the remote shell reads the variables, as in shell steps.
- Values reach module scripts only as `TIMEOPS_MODULE_*` environment variables; `copy` content travels base64 (exact
  bytes, trailing newlines kept). Each module script starts with `# timeops-module: <module> <phase>`.

**Helm** (`helm`, `helm_repository`) runs the helm CLI on the machine (install it with the `helm-cli` profile; helm 4,
or helm 3 ≥ 3.13). `helm` reads the release (`helm get metadata` + `helm get values`) and upgrades only
when the chart, an exact `chart_version`, the user values or the status (not `deployed`) differ; a version constraint
(`~1.2`) is not compared. Apply is `helm upgrade --install --reset-values -f <values>`, re-read to verify; `absent` is
`helm uninstall` (`--keep-history` when `purge: false`; an `uninstalled` release counts as absent). `atomic` is
`--atomic` on helm 3 and `--rollback-on-failure` on helm 4.

- `values` keep YAML's types: `tag: "1.10"` stays a string, `replicaCount: 2` a number, `enabled: true` a boolean;
  `$TIMEOPS_*` references are expanded first (so `replicas: $TIMEOPS_INPUT_REPLICAS` is a number). They travel as
  base64 JSON (≤ 65536 bytes) into a private temp file (`umask 077`, deleted after), never on the command line.
  Secrets in values come from `sensitive` inputs.
- On k3s, set `kubeconfig: /etc/rancher/k3s/k3s.yaml` and `become: true`. Repositories are per user: use the same
  `become` for `helm_repository` and `helm`.
- Not supported yet (rejected by the parser): `values_files`, `set_values`, repository credentials, `post_renderer`,
  `force`, `replace`, `reuse_values`, `skip_crds`, `context`/`host`/`api_key`, `history_max` and the other flags; and
  `helm diff`-based change detection.

```yaml
- name: Add the jetstack repository
  module:
    helm_repository: { name: jetstack, url: https://charts.jetstack.io }
  become: true
- name: Install cert-manager
  module:
    helm:
      name: cert-manager
      namespace: cert-manager
      chart_ref: jetstack/cert-manager
      chart_version: $TIMEOPS_INPUT_CERT_MANAGER_VERSION
      create_namespace: true
      wait: true
      kubeconfig: /etc/rancher/k3s/k3s.yaml
      values:
        crds: { enabled: true }
  become: true
```

Porting an existing role: a module task → `module: { <name>: <same args> }`; `register` → `output`, `no_log` → `sensitive`,
`changed_when: false` → `changedWhen: false`, `retries`/`delay` → `retries`/`delaySeconds`, `become` stays;
`{{ var }}` → `$TIMEOPS_INPUT_<VAR>`; anything without a module → a `shell` module or a shell `check`/`run` step.
Not supported: `when`, `loop`, `until` expressions, handlers, Jinja2. User-written profiles come later (roadmap 5.9).

## Templates, workspace profiles and secrets

- The built-in profiles below are **templates** (`GET /api/v1/profile-templates`, list + detail); later they may come
  from a cloud catalog. **Add** copies one into the workspace (`provision_profiles`), where the user edits and manages
  it; it never follows later template changes. Runs start from YAML (template, workspace profile or edited) and store
  that YAML as their snapshot. API: `docs/api/profiles.md`.
- **YAML is code and holds no secrets.** Put secrets in `sensitive: true` inputs (entered when running, never stored);
  the parser rejects a `default` on a sensitive input.

## Built-in profiles

| Profile | What it does |
|---|---|
| `hello` | Harmless diagnostic: `copy` writes `/tmp/timeops-hello`, `shell` reads uptime (inputs, outputs, modules) |
| `base` | `package` (curl, ca-certificates, ufw), `ufw` allows the SSH port, then enables the firewall (`verifyConnectivity`) |
| `k3s-server` | Pinned k3s server, single node: shell firewall step (no-op without ufw), shell install, `shell` waits for Ready (`retries: 60`, `delaySeconds: 5`), reads the node token (`sensitive`) |
| `helm-cli` | Pinned helm CLI (`version` input, default `v4.3.3`) from get.helm.sh, sha256 checked, to `/usr/local/bin/helm`; `ok` when that version is installed |
| `helm-cli-uninstall` | Removes `/usr/local/bin/helm` and root's helm repositories, cache and plugins (`shell` with `removes`: a machine without helm is `ok`), then verifies no `helm` is left on `PATH`. **Releases in the cluster stay** (uninstall them with `helm` `state: absent` first) |
| `k3s-uninstall` | **Destructive**: k3s's own `k3s-uninstall.sh` / `k3s-agent-uninstall.sh` (`shell` with `removes`, so a machine without k3s is `ok`), deletes the 6443 ufw rule, verifies k3s is gone. Deletes all cluster data on the machine; touches nothing outside k3s |
| `docker` | Pinned Docker Engine (`version` input, default `29.10.1`) and Compose plugin (`compose_version` input, default `5.8.1`): Docker's apt repository with its signing key checked by fingerprint, `docker-ce`/CLI and `docker-compose-plugin` held at those versions (run it again with other inputs to upgrade or downgrade), buildx plugin, service started; `ok` when both versions are installed. On a Kubernetes node (`/var/lib/kubelet`, or a `kubelet`/`k3s`/`rke2`/`k0s`/`microk8s` binary) it merges `"ip-forward-no-drop": true` into `/etc/docker/daemon.json` before Docker starts (Docker 28+: no FORWARD DROP policy, so pod traffic keeps flowing); elsewhere Docker keeps its defaults. No warning: the machine is the user's. **Network address pools**: Docker's defaults hold about 30 networks and every compose project takes one, so when `daemon.json` has no `default-address-pools` it adds one with /24 networks cut from `address_pool` (default `10.200.0.0/16`: 256 networks; /20 or larger; pick a range the LAN / VPN does not use); pools set by hand are kept. A running Docker is restarted for it only when no container runs, else the pools apply at its next restart |
| `docker-uninstall` | Stops and removes Docker's packages (Docker's and the distribution's `docker.io`) and its apt repository; a machine without Docker is `ok`. Images, containers and volumes (`/var/lib/docker`) **stay** unless `delete_data: true` (destructive). Never touches k3s (its containerd lives in `/var/lib/rancher/k3s`) |

`base`, `k3s-server`, `k3s-uninstall`, `helm-cli`, `helm-cli-uninstall`, `docker` and `docker-uninstall` (and the helm modules) are written but not yet verified on a real
VM (roadmap 5.8).
