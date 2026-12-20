# Workspace variables (design, 2026-12-20)

Workspace **variables** hold configuration that is not secret (an API URL, a log level, a feature flag, a public
hostname). Applications reference them as `${{ vars.NAME }}`, next to `${{ secrets.NAME }}`. They live in the same
secret groups as secrets, so one chart or compose file serves every environment: the attached group changes, the
source does not.

Plan context: `docs/application-delivery.md` ("Secret groups", "Environments and promotion"). Related specs:
`2026-11-11-workspace-secrets-design.md`, `2026-11-12-secret-groups-design.md`, `2026-12-04-docker-secrets-design.md`.

## Why

A value that differs per environment but is not secret has no good place today:

- On Kubernetes, `${{ secrets.NAME }}` in a rendered manifest is allowed only in a Secret's `stringData` / `data`
  (`SecretPlaceholders`); anywhere else the run fails. So an `API_URL` cannot go into a ConfigMap, an `env[].value` or
  an annotation through a reference.
- Forced into a secret, it is masked in logs and diffs, write-only in the UI and never recorded on a run, which makes a
  plain URL hard to read, check and compare.
- Written literally in each application's values, it must be edited in every application and every environment by hand.

## Goals

- `${{ vars.NAME }}` resolves from the application's attached groups with the same rule as secrets (last group holding
  the name wins) and the same scope checks (cluster + namespace pattern + environment), on save and at run.
- Allowed in **any string value**: Helm values, YAML manifests (ConfigMap, `env[].value`, annotations, …), a chart's
  own rendered output, a Docker compose file.
- Values are readable: returned by the API, shown in the UI, visible in logs, plans and diffs, and **recorded on each
  run** (decided 2026-12-20).
- A changed variable shows "needs apply" on the applications that resolve it, and has "Save and apply" like a secret.
- A changed variable read through a ConfigMap (or Secret) **rolls the pods** that read it (decided 2026-12-20).

## Non-goals

- Per-application variables: a value used by one application only is written in its values or compose file.
- Typed variables (number, bool, list): every value is a string, like an environment variable.
- External providers for variables (Key Vault, …): later, with the group provider work.
- Docker template inputs given as `${{ vars.NAME }}`: later (template secret inputs keep accepting only a secret).
- Promotion between environments.
- MCP tools for variables (the MCP server has no secret tools either).

## Anti-goals (failure even if it works)

- A secret value reachable through the variable path: a variable that expands to a secret, a `vars.` lookup that
  finds a secret, a secret value written into a ConfigMap or a run record because of a variable.
- Pods restarting on every apply although no variable changed.
- Any change to how `${{ secrets.NAME }}` behaves today, including the existing `timeops.io/secrets-checksum`
  annotation (a changed annotation restarts every stamped workload after the upgrade).

## Approaches

| | Approach | Trade-off |
|---|---|---|
| **A (picked)** | New table `workspace_variables` in the **existing secret groups**; own namespace `vars.` | One group per environment holds both kinds; apps keep attaching one list of groups; scopes reused. Secret code (encryption, masking, write-only) stays untouched. Costs a second entity and API |
| B | One table with an `is_secret` flag (variables as unencrypted secrets) | Smallest schema change, but every secret code path must branch on the flag; one missed branch leaks or masks wrongly; flipping a flag would move a value between encrypted and plain |
| C | Separate variable groups attached separately | Clean split, but users manage two group lists per application and keep them in step per environment; scopes duplicated |

A was chosen in the conversation of 2026-12-20: it gives one place per environment (like the "variable group"
model of CI/CD tools) while keeping secrets and variables apart in storage and in the reference syntax.

## Decisions

| Topic | Decision |
|---|---|
| Name | "Variables", reference `${{ vars.NAME }}`. Pairs with `${{ secrets.NAME }}`, the naming most users know |
| Entity | `WorkspaceVariable : AggregateRoot` in `TimeOps.Domains`: `WorkspaceId`, `GroupId`, `Name`, `Description?`, `Value`. Table `workspace_variables`, unique `(group_id, name)`, FK to `secret_groups` (same cascade pattern as `workspace_secrets`: database cascade only for workspace delete; every "cannot delete" rule is the service's) |
| Name rules | Same as secrets: normalized to UPPER_SNAKE_CASE (`SecretNames`), `^[A-Z][A-Z0-9_]{0,99}$`, never renamed (delete and create). A variable and a secret may share a name: they are different namespaces |
| Value | Plain text, not empty, ≤ **4000** UTF-8 bytes (*our call*: URLs, hostnames, flags; larger config files belong in compose `configs:` or a volume, and the value is copied into every run record). Stored byte for byte (not trimmed). No control character other than tab and newline; no carriage return (compose env files cannot hold one, `ComposeEnvFile.CanHold`). Unpaired surrogates refused |
| No nesting | A value containing `${{` is **refused on save** (400 `VALIDATION_FAILED` on `value`, message: put a value combining a secret in a Secret's `stringData`). At run time a value is always literal text, never resolved again (decided 2026-12-20), which also covers values saved through any other path |
| Separate namespaces | `vars.NAME` looks only at variables, `secrets.NAME` only at secrets. Never a fallback from one to the other |
| Groups | Reuse `SecretGroup` (table, code and API names unchanged here; the UI says **"Variable groups"**, see "Follow-up: rename"). A group holds secrets and variables. Group delete is refused while it holds variables too (`SECRET_GROUP_NOT_EMPTY`). `SecretGroupResponse` gains `variableCount` |
| Resolution | The last-wins rule stays in **one place**: generalize `SecretResolution.Resolve` over "something with a `GroupId` and a `Name`" (or an equivalent shared helper) and call it for both kinds; no second copy of the rule |
| Scopes | Unchanged rule. An application whose source references a variable is checked against the scopes of its attached groups exactly as for secrets (already true: scopes apply to attached groups, not per reference) |
| Placement (Kubernetes) | Helm values: any string value (as secrets). YAML manifests and rendered manifests: **any string value**, unlike secrets, **except the object's identity** (`apiVersion`, `kind`, `metadata.name`, `metadata.namespace`: they are read before substitution, and group scopes are checked against the namespace). Never in a key. The result is always a string, so a numeric field of a plain manifest (`replicas`) cannot take one; in a chart's values it can, because the template prints it |
| One pass | Variables and secrets are substituted in the **same** pass over each scalar (`SecretPlaceholders` tokenizer gets a second prefix; a token carries its kind). With `keepEscaped`, every `${{` in a substituted value is written `$${{`, so the pass after helm cannot resolve text that came from a value |
| Unknown name | Save: `APP_VARIABLE_UNKNOWN` / Docker equivalent with the closest-name suggestion (as `APP_SECRET_UNKNOWN`). Run: the run fails before connecting, naming the missing variables |
| Existing sources | Today `${{ vars.X }}` is a malformed reference: refused on save, kept as written at run. After this change a source saved before secrets existed (lenient at run) that holds a literal `${{ vars.X }}` fails at run as an unknown variable; `$${{` keeps it literal. Same precedent as secrets (`docs/application-delivery.md`) |
| Masking | Variables are not masked (`ValueMask` is fed secret values only). `LeakScanner` unchanged (secrets only) |
| Run record | `application_runs` and `docker_application_runs` get `variable_values_json`: name → `{ groupId, value }` of every variable the run resolved (null until resolved). Bounded: ≤ 100 variable names per application (as `App.MaxSecretNames`) × 4000 bytes |
| Needs apply | An applied application needs apply when a referenced variable now resolves to another group or another value than its last successful apply recorded, a referenced variable was not used yet, or a recorded one is no longer referenced (mirror of `AppSecretReferences.Changed`; compared on value, so saving the same value is not a change) |
| Source refs | `variable_refs_json` on `applications` and `docker_applications` (names the source references), next to `secret_refs_json`, for "in use" and "needs apply" |
| Rendered refs | Variables referenced only by a chart's own values / templates are recorded on apply like `rendered_secret_refs_json` (a `rendered_variable_refs_json` column on `applications`), so "in use", "needs apply" and "Save and apply" cover them |
| In use | A variable is in use when an application (Kubernetes or Docker) **resolves it** (references the name, no later attached group holds it). Delete refused: `VARIABLE_IN_USE`, names them |
| Save and apply | `POST …/variables/{id}/apply`, same contract and sequencing as secrets (`SecretApplySequencer`: last successful apply's snapshot, current variable values, one application per cluster at a time; **Kubernetes applications only**, as for secrets: a Docker application shows "needs apply" and is applied from its own page; protected environments unchecked by default). **One queue** for both kinds: `secret_apply_items` gets a nullable `variable_id` (FK `workspace_variables`) and `secret_id` becomes nullable, exactly one of them set (check constraint), so "one application per cluster at a time" holds across a secret apply and a variable apply |
| Rollout (Kubernetes) | New annotation **`timeops.io/variables-checksum`** on the pod template of Deployments, StatefulSets, DaemonSets and CronJobs (Jobs are immutable), computed from the ConfigMap and Secret keys the pod spec reads (`configMapKeyRef`, `envFrom.configMapRef`, `configMap` volumes, projected `configMap` sources; and the Secret references `RolloutStamp` already reads) whose rendered value **holds a variable value the run resolved** (a Secret key: the `ValueMask.Holds` rule; a ConfigMap key: also a value under 4 characters standing alone between non-alphanumeric characters). A value the template transforms (a hash, base64 in a ConfigMap) is not recognised. Separate from `secrets-checksum`, so existing workloads keep their annotation and do not restart on upgrade. Variables written straight into the pod spec need no stamp (the template changes by itself). *Corrected in the final review:* the hash covers the variables' values only, not the text around them; keys TimeOps substituted itself are known exactly (`Manifest.VariableKeys`); in text from helm a short value also counts next to a unit (`30s`), not inside a longer number or word |
| Existing Secrets | `SecretPreserver` keeps the cluster's value of an existing Secret key unless it holds a secret-store value. *Corrected in the final review (2026-12-20):* variables do **not** count as store values; they are ordinary text, and a chart's generated password next to one would be replaced on every apply. `VariableMerge` replaces only the variable's part (values of earlier applies → the current one), and keeps the cluster's text when that is not certain. In plain YAML the key is applied as written |
| Rollout (Docker) | Compose recreates a service whose environment changed. To verify against real Compose (as the Docker secrets work did): a change inside an inline `configs: content:` also recreates the service; if it does not, the builder adds the equivalent (a label with a hash of the resolved variables the service's configs use) and records it in `.claude/rules/docker.md` |
| Docker | Each `${{ vars.NAME }}` in the compose file becomes `${TIMEOPS_VAR_NAME}` (`ComposeEnvFile.VariablePrefix = "TIMEOPS_VAR_"`), values go into the same `.timeops.env` file as secrets, so a value never passes through YAML. Docker applications accept only groups without scopes today; that rule is unchanged |
| Permissions | Names and values are visible to every workspace member. New `variables.edit` (`Permissions.Variables.Edit`) for create, update, delete and "Save and apply" (which also needs `apps.deploy`, as for secrets); granted like `secrets.edit` (admins hold all; not granted to `user` by default). No `reveal` permission (nothing to reveal). Creating, editing and deleting **groups** keeps requiring `secrets.edit` (unchanged) |
| Audit | `variable.create`, `variable.update`, `variable.delete` (category of workspace secrets): group and name, and whether the value changed; values are not copied into the audit log (the runs record what was applied) |
| API | `GET/POST /api/v1/workspaces/{ws}/variables`, `PUT/DELETE …/variables/{id}`, `POST …/variables/{id}/apply`. `WorkspaceVariableResponse { id, name, description, value, groupId, groupName, usedBy: [{ appId, appName, runtime: cluster \| docker, location, appliedValue, environment }], createdAt, createdBy, updatedAt, updatedBy }`. Errors: `VARIABLE_NOT_FOUND`, `VARIABLE_NAME_TAKEN`, `VARIABLE_IN_USE`, plus `VALIDATION_FAILED` / `SECRET_GROUP_NOT_FOUND`. Text fields follow SEC-54 like secret descriptions |
| Layers | Interface `IVariableService` in `Application/Features/Variables/`, `VariableService` in `Infra/Services/Variables/`, `IWorkspaceVariableRepository` (every method takes `workspaceId`), validators, `VariableErrors` catalog, endpoints `IEndpoint` under `/api/v1` with `.RequirePermission`. No mediator, no `AppDbContext` in services |
| Migrations | One migration per provider (SQLite and Postgres): `workspace_variables`, `variable_values_json` on both run tables, `rendered_variable_refs_json` on `applications`, `variable_refs_json` on `applications` and `docker_applications`, nullable `variable_id` on `secret_apply_items`. `docs/database.md` updated |

## UI

- New page **`/variables`** next to Secrets in the navigation, built like `/secrets`: list (name, group, value
  truncated with copy, description, updated, used by, "N need apply"), the same group filter, the same **Groups**
  sheet (it shows secret and variable counts), New / Edit variable (group select, name preview, value, description),
  Delete disabled with the reason while in use, "Save and apply" after an edit when applications need it.
- Editors that have "Insert secret" (application values / YAML, compose editor) get **Insert variable** next to it,
  listing only the variables the attached groups resolve, with the group badge.
- Run pages show the variables a run applied (name, group, value); a plan shows changed variable values in its diff.
- Every "Secret group(s)" label becomes **"Variable group(s)"** (groups sheet, application and Docker forms, filters,
  messages shown to users, Api error messages included; error codes stay).
- `docs/ui.md` describes the page and the editor button; `docs/user-guide/` gets a variables page.

## Docs to update

`AGENTS.md` (a "Workspace variables" line in Decisions), `docs/api/variables.md` (new), `docs/api/secrets.md`
(groups hold variables too, `variableCount`, `SECRET_GROUP_NOT_EMPTY`), `docs/api/docker.md`, `docs/database.md`,
`docs/ui.md`, `docs/user-guide/`, `docs/application-delivery.md` (a "Variables" subsection under secret groups),
`.claude/rules/docker.md` (the `TIMEOPS_VAR_` prefix), `.claude/rules/kubernetes.md` (the second checksum annotation).

## Tests (first, per AGENTS.md)

Behaviour:
- Resolution: last group wins; scope denial on save and at run; unknown name with suggestion.
- Kubernetes: `${{ vars.X }}` in a ConfigMap, `env[].value`, an annotation and a chart's own template is substituted;
  the run records name → group + value; "needs apply" after a value change, not after saving the same value.
- Rollout: changed variable in a ConfigMap read by `envFrom` / `configMapKeyRef` / a volume changes
  `timeops.io/variables-checksum`; unchanged values leave it unchanged; `timeops.io/secrets-checksum` of existing
  workloads is byte-for-byte the same as before.
- Docker: reference → `${TIMEOPS_VAR_X}`, value in `.timeops.env`, container sees the exact bytes; change recreates.
- Delete in use refused; group with variables cannot be deleted; "Save and apply" runs the right applications.
- Both database providers.

Attacker (`.claude/rules/secure-coding.md`):
- A variable value `${{ secrets.DB_PASSWORD }}` is refused on save; forced into the table, the run deploys it as literal
  text and the secret value appears nowhere (ConfigMap, run record, logs).
- `${{ vars.DB_PASSWORD }}` where only a secret `DB_PASSWORD` exists: unknown variable, never the secret's value.
- A value with quotes, `: `, newlines, `{{ }}`, `$`, backticks stays one string scalar in YAML and one exact value in the
  env file (no structure change, no compose interpolation).
- A reference in a key is refused; a variable of a group the application may not use (scopes) fails save and run.
- A secret still cannot be referenced outside a Secret after the tokenizer change (existing placement tests stay green).
- A user without `variables.edit` gets 403/404 per the endpoint conventions; values are readable by members only.

## Follow-up: rename to `variable_groups` (separate change, not in this one)

*Done 2026-12-20* (migration `RenameSecretGroupsToVariableGroups`, both providers; the API kept no old routes).

Decided 2026-12-20: once groups hold both kinds, `secret_groups` is the wrong name. The rename is its own change after
this one, so this diff stays about variables. Only names that became wrong change:

| Today | After the rename |
|---|---|
| `secret_groups` | `variable_groups` |
| `secret_group_scopes` | `variable_group_scopes` |
| `app_secret_groups` | `app_variable_groups` |
| `docker_app_secret_groups` | `docker_app_variable_groups` |
| `secret_apply_items` (by then `secret_id` or `variable_id`) | `apply_items` |
| `secret_group_ids_json` on both run tables | `variable_group_ids_json` |
| C# `SecretGroup*` | `VariableGroup*` |
| `/secret-groups`, `secretGroupIds`, `SECRET_GROUP_*` | `/variable-groups`, `variableGroupIds`, `VARIABLE_GROUP_*` |

- Unchanged, because they hold only secrets: `workspace_secrets`, `secret_versions_json`, `secret_refs_json`,
  `rendered_secret_refs_json`, `WorkspaceSecret`.
- **Never change the `ISecretProtector` purpose of workspace secrets** (`SecretPurposes.WorkspaceSecret`): stored
  values could no longer be decrypted.
- Migrations on both providers rename tables and columns in place (data and ids kept), never drop and create.
- The API rename breaks clients; whether the old route and fields stay for a while is decided in that change's spec.

## Left to the builder

- How `SecretResolution` is generalized (generic over an interface or a shared helper), as long as the last-wins rule
  exists once.
- Whether `SecretPlaceholders` is renamed (e.g. `Placeholders`) or keeps its name with a token kind; the public
  behaviour for secrets must not change.
