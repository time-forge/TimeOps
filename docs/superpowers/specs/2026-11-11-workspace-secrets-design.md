# Workspace secrets for applications

Date: 2026-11-11. Status: **agreed in conversation** (builder check done; its two questions answered by the user). Builds on
`2026-11-10-kubernetes-deploy-design.md` (applications, runs) and `2026-11-11-app-source-encryption-design.md`.

## Why

Charts need passwords (`auth.rootPassword`) and YAML needs Secret data. Today users paste them into the application's
YAML or values: encrypted at rest, but copied into every application, shown in every editor and run snapshot, and
changed in many places. Every platform studied (release tools, CI/CD platforms, PaaS platforms, GitOps tools with
external secret operators or encrypted files) does the same thing instead: a secret is created **once**, in a scoped store, **write-only**, and
applications **reference it by name**; the value is resolved at deploy time and never stored with the deployment.

## Goals

- Create a secret once per workspace; reference it from any application of the workspace.
- The value is write-only: never returned by the Api, never shown, never logged, never stored in a run.
- Work for the sources TimeOps has (Helm repo, OCI, YAML) and define the rule for Kustomize / Git sources later.
- Deliver secrets the way the platforms recommend: into Kubernetes **Secret objects**, which workloads read with
  `secretKeyRef` / `envFrom` and charts with `existingSecret`.
- Changing a secret's value tells the user which applications need a new apply.

## Non-goals (this step)

- External stores (Azure Key Vault, HashiCorp Vault, AWS) through External Secrets Operator: next step, TimeOps then
  generates `ExternalSecret` objects and holds no value.
- Per-application or per-environment secrets, value history / rollback of values, role-based access to secrets.
- Non-secret variables (`${{ vars.X }}`): reserved syntax, not built.
- Kustomize and Git sources (the rule is written below; the sources do not exist yet).

## Anti-goals

- A missing secret that silently deploys an empty value (a known complaint about other tools): always a failure.
- Secret values in Deployment specs, ConfigMaps, annotations or anything `kubectl get` shows in plain text.
- Text substitution that a value can break (quotes, newlines, `: ` in a password).

## Decisions (user)

| Topic | Decision |
|---|---|
| Name | UI "Secrets"; C# `WorkspaceSecret`, table `workspace_secrets` (not `Secret`: clashes with Kubernetes `kind: Secret` and `ISecretProtector`) |
| Scope | Unique per workspace |
| Reference syntax | `${{ secrets.NAME }}` (GitHub Actions style; `secrets.` keeps room for `vars.` later). Whitespace inside the braces is ignored (`${{secrets.X}}` = `${{  secrets.X  }}`). One spelling only: `${{ NAME }}`, `${{ secret.NAME }}` and non-canonical names (`secrets.db-password`) are refused on save with the canonical form as a suggestion, never rewritten silently. `secrets` is lower case; the name is UPPER_SNAKE_CASE |
| Name convention | One convention for the platform: **UPPER_SNAKE_CASE**. Input is normalized the same way in the frontend (live preview "will be saved as `DB_PASSWORD`") and the backend (source of truth): trim → `-`, space and `.` become `_` → repeated `_` collapse → upper case → must match `^[A-Z][A-Z0-9_]{0,99}$` (no leading digit, ASCII only). A name that collides after normalization is a 409 |
| Trim | Names only. Values are stored byte for byte (passwords may start or end with spaces; keys and certificates need their final newline) |
| Changed value reaches the cluster | On apply, a value that comes from the store **always replaces** the cluster's value, everywhere it lands (managed Secret, YAML `stringData`, a Secret the chart renders from values). Values a chart generates itself keep today's rule (existing keys keep the cluster's value unless `overwriteSecrets`) — like `helm upgrade` + `lookup`, which `helm template` cannot run |
| Pods pick up the change | Automatic rollout: TimeOps stamps `timeops.io/secrets-checksum` on the pod template of every Deployment / StatefulSet / DaemonSet (and CronJob job template) of the application that reads a Secret holding store values; a new value changes the checksum and Kubernetes rolls the pods (Helm's checksum-annotation practice; no controller to install) |
| Values leaking out of Secrets (Helm) | The chart decides where values go; after rendering, a store value found outside a Secret's data (env `value`, ConfigMap, annotation…) is a **warning** on the plan and the run ("`DB_PASSWORD` appears in Deployment/web: visible to anyone who can `kubectl get` it"), not a failure. YAML sources are already restricted on save |
| Saving a new value | A dialog lists the applications using the secret with a checkbox each; default **"Save and apply the selected applications"**, alternative "Only save". The automatic apply **re-runs the application's last successful apply snapshot with the new values** ("run again from run X"), so unapplied edits of its YAML / values are never shipped by a secret change |

## Builder's calls (to check)

### Store

- `workspace_secrets`: `id`, `workspace_id` (FK, cascade), `name` (100, unique `(workspace_id, name)`; stored
  normalized, so no extra normalized column), `description` (500, nullable), `value_ciphertext` (through
  `ISecretProtector`, purpose `workspace-secret`; value ≤ 32000 UTF-8 bytes, column sized for its ciphertext),
  `version` (int, starts at 1, +1 on every value change), audit columns.
- Names cannot be renamed (references would break): delete and create.
- Deleting a secret that an application references → 409 `SECRET_IN_USE` naming the applications.

### Referencing (where a placeholder may appear)

Placeholders are resolved on **parsed YAML string scalars**, never on raw text, so a value with quotes, newlines or
`: ` cannot change the document's structure. A placeholder may be the whole scalar or part of it
(`postgres://app:${{ secrets.DB_PASSWORD }}@db/app`); the result is always a string. `$${{` is an escape for a literal
`${{`.

| Source | Allowed in | Refused (400 on save) |
|---|---|---|
| Helm repo / OCI | Values YAML, any string value (the chart decides where it goes) | Keys of the values YAML |
| YAML | `stringData` values of `kind: Secret` objects | Anywhere else (Deployment `env.value`, ConfigMap, annotations, `data` — the message says: use a Secret's `stringData` and `secretKeyRef`) |
| Kustomize / Git (later) | Same as YAML, applied to the build output; generator source files are out of scope (their base64 hides placeholders) | |

### Managed Secret (the recommended delivery)

- An application can declare a **managed Secret**: a name (default `<app>-secrets`) and the list of workspace
  secrets it contains (keys = secret names). TimeOps renders it as one more `kind: Secret` object in the
  application's namespace, owned and inventoried like every other object (prune / uninstall), applied in the Secret
  rank of the apply order.
- Helm charts use it through their `existingSecret`-style values; YAML workloads through `secretKeyRef` / `envFrom`.
- A managed Secret always takes the store's value (the "existing keys keep the cluster's value unless
  `overwriteSecrets`" rule is for Secrets the chart generates, not this one).

### Validation on save (create / update application)

- Every referenced name exists in the workspace; otherwise 400 with the closest existing name as a suggestion
  ("no `db-password`: did you mean `DB_PASSWORD`?").
- Placement rules above.
- The application stores the **names** it references (`applications.secret_refs`, plain: names are not secret), so
  "in use" checks and "needs apply" do not decrypt sources.

### Runs

- A run's snapshot keeps the references, never values. Values are decrypted at execution time, in memory, for the
  renderer and the managed Secret only; rendered manifests are never stored (unchanged).
- The run records which version of each secret it used (`application_runs.secret_versions`).
- A secret deleted before execution fails the run ("secret `X` no longer exists"); nothing is applied.
- "Run again from run X" uses the snapshot's references with the **current** values (values are never stored).
- Log lines and error messages of a run have every resolved secret value (4 characters or more) replaced by `****`
  before they are stored or streamed (Helm stderr and API validation errors can echo values).
- Plan / diff keep showing Secret key names only (unchanged).

### Store values always win (engine)

- The engine stays unaware of workspace secrets (`TimeOps.Kubernetes` references no TimeOps project). It receives a
  generic set of **values that must be applied as given** (the resolved store values of this run). A Secret data key
  whose decoded value equals one of them, or contains one (values of 4 characters or more), is applied as rendered,
  whatever `overwriteSecrets` says; other keys keep today's preservation.
- The same set drives the leak warning (search outside Secret data) and log / error masking.

### Automatic rollout

- Workloads considered: Deployment, StatefulSet, DaemonSet, CronJob (job template), Job is left alone (immutable
  pod template). A workload "reads" a Secret when its pod spec references it by name (`env.valueFrom.secretKeyRef`,
  `envFrom.secretRef`, `volumes[].secret`, `projected` sources) and that Secret holds store values in this render.
- Checksum = SHA-256 over the sorted `(secret name, key, value)` triples the workload reads; only the checksum is
  written, never a value. Unchanged values → unchanged checksum → no rollout.

### Applying after a value change

- `POST /workspaces/{ws}/secrets/{id}/apply` `{ appIds[] }` (also sent by the save dialog): for each application,
  start an apply from its last successful apply run's snapshot with the current values. Applications never applied
  (or uninstalled: no inventory) are skipped; one whose last apply failed uses its last **successful** snapshot.
- One active application run per cluster stays the rule: applications on the same cluster are applied **one after
  another** (the next one starts when the previous run ends, in the order listed), clusters in parallel. An
  application with an active run is queued behind it. A failure does not stop the others; the response / dialog
  lists every application with its run link or the reason it was skipped.
- Database passwords: most database charts set the password only at first install, so changing the secret does not
  change the password inside the database. The secret page says so: change it in the database first, then update the
  secret and apply its consumers. TimeOps does not rotate passwords inside databases.

### "Needs apply"

- An application whose last successful apply used an older version of any referenced secret (or a secret it no
  longer references) shows "secrets changed — apply to update". The secret's page lists the applications using it.

### API (sketch)

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/workspaces/{ws}/secrets` | `WorkspaceSecretResponse[]` `{ id, name, description, version, updatedAt, updatedBy, usedBy: [{ appId, appName }] }` — never the value | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/workspaces/{ws}/secrets` | `{ name, value, description? }` → response (name normalized) | 400 `VALIDATION_FAILED`, 409 `SECRET_NAME_TAKEN` |
| PUT | `/workspaces/{ws}/secrets/{id}` | `{ value?, description? }` (a value bumps `version`) | 400, 404 `SECRET_NOT_FOUND` |
| DELETE | `/workspaces/{ws}/secrets/{id}` | 204 | 404, 409 `SECRET_IN_USE` |

Application create / update gain the managed Secret fields and new 400 details for unknown references and refused
placements; `AppResponse` gains `secretRefs`, the managed Secret and `secretsChanged`.

### UI

- Global navigation: **Secrets** (workspace scope, under Infrastructure next to Applications): list (name,
  description, version, updated, used by), create dialog (name with the normalized preview, value in a masked
  textarea, description), "Set new value", delete with type-to-confirm (refused while in use, listing the apps).
- Application form: "Insert secret" picker that inserts `${{ secrets.NAME }}` at the cursor; managed Secret section
  (name + chosen secrets); a hint when a name will be read as an environment variable.
- Application detail: "secrets changed — apply to update" banner.
- Save-new-value dialog: the applications using the secret (cluster, version they run), checkboxes, default "Save and
  apply", "Only save"; then each application's run link or skip reason.
- Plan / run: the leak warning when a store value appears outside a Secret.

### Shared normalization

One normalization function per side (C# and TypeScript) with the same table of input → output cases checked by the
backend tests; the frontend has no test runner, so its function mirrors the documented table.

## Left to the builder

Column sizes not fixed above, the exact error message texts, the managed Secret's default name collisions, query
indexes, how "used by" is computed (from `secret_refs`), the placement of the picker, how the per-cluster sequence is
driven (a queue in the run worker or a follow-up started when a run ends), test layout.
