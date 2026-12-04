# Docker applications: workspace secrets (phase 2)

Status: phase 2a being built (2026-12-04); phase 2b planned. Follows
`docs/superpowers/specs/2026-12-04-docker-target-design.md` (phase 1) and the workspace secrets / secret groups specs
(`2026-11-11-workspace-secrets-design.md`, `2026-11-12-secret-groups-design.md`).

## Goal

A Docker application's compose file references workspace secrets as `${{ secrets.NAME }}`, like Kubernetes
applications: no password in the compose file TimeOps stores, one secret store for both kinds of application, values
resolved per run and never stored.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Syntax | `${{ secrets.NAME }}` in **any string value** of the compose file (not in keys); `$${{` is a literal `${{`. Checked on save with `SecretPlaceholders.ScanValues` (same rules as Helm values) | One syntax for both kinds of application; compose has no Secret object to restrict references to |
| Values | The existing `workspace_secrets` / `secret_groups` | Same secret for a cluster and a Docker application; encryption, versions, reveal audit already exist |
| Attached groups | Table `docker_app_secret_groups` (ordered, the last group holding a name wins; `SecretResolution`) | Docker tables are separate (phase 1 decision); a real FK to `docker_applications` |
| Group scopes | **Phase 2a: only groups without scopes** can be attached to a Docker application (`DOCKER_APP_SECRET_GROUP_SCOPED`); adding scopes to a group a Docker application attaches is refused | Scopes name clusters and namespaces today; a restricted group must never become usable on a Docker host by accident. Docker host scopes: phase 2b |
| On the host | The run resolves the values and writes them to `~/.timeops/docker/<app>/.timeops.env` (mode 600, through the script like the compose file). The compose file sent to the host has each reference replaced by `${TIMEOPS_SECRET_<NAME>}` and every other `${{` written `$${{` (`SubstituteValues(…, keepEscaped: true)`); every compose command passes `--env-file` (the project's own `.env` first when it exists, then `.timeops.env`) | The compose file on the host holds no value; compose interpolates the variables itself, so a value never passes through YAML |
| `.env` encoding | Always double quoted: `\` → `\\`, `"` → `\"`, `$` → `$$`, newline → `\n`. A value with a carriage return fails the run (compose's `.env` cannot hold one) | Checked against Compose 2.32 (values with quotes, `$`, backticks, `${…}`, `#`, tabs and newlines reach the container byte for byte) |
| Plan | Validate and dry run use a temporary env file (`mktemp`, removed on exit), never the project's `.timeops.env` | A plan writes nothing on the host and compares with the new values |
| Uninstall | `compose down`, then `.timeops.env` is deleted (the compose file and volumes stay as before) | Secrets do not stay on a host whose application is gone |
| Masking | Every resolved value is masked in run lines, step messages, the error and the dry-run changes (`ValueMask`) | Compose may echo a value (an interpolation error, a container log line) |
| Records | `docker_applications.secret_refs_json` (names the compose file references); runs snapshot `secret_group_ids_json` and record `secret_versions_json` (name → group + version, never values) | Same as Kubernetes applications: "which version did this run use" |
| Secret deletes | A secret a Docker application resolves to, and a group a Docker application attaches, cannot be deleted (`SECRET_IN_USE` / `SECRET_GROUP_IN_USE`, the existing codes, naming the Docker applications) | Deleting one would break the next run |

## Phase 2a (this change)

- Domain: `DockerApp` attaches secret groups (`DockerAppSecretGroup`, default group on create), keeps
  `SecretRefsJson`; `DockerAppRun` snapshots `SecretGroupIdsJson`, records `SecretVersionsJson`.
- Migration `AddDockerSecrets` (both providers): table `docker_app_secret_groups`; columns
  `docker_applications.secret_refs_json`, `docker_application_runs.secret_group_ids_json` / `secret_versions_json`.
- Api: `secretGroupIds` on create / update (null on create = the default group; null on update = keep), returned on
  the application with the referenced names; run detail returns `secretVersions` and `secretGroups` (name → version,
  name → group name). Errors `DOCKER_APP_SECRET_UNKNOWN`, `DOCKER_APP_SECRET_GROUP_UNKNOWN`,
  `DOCKER_APP_SECRET_GROUP_SCOPED`.
- Engine: env file content on Validate / DryRun (temporary file) and Write (`.timeops.env`); `--env-file` on every
  compose command; Down removes `.timeops.env`.
- Secret groups: delete and scope changes account for Docker applications; secrets: delete accounts for them.
- UI: secret group picker (the default group plus one, like Kubernetes applications) on create and edit; secrets
  used by the run on the run page.

## Phase 2b (later)

- **Docker host scopes**: `secret_group_scopes.docker_host_id` (nullable, composite FK, cascade like `cluster_id`); a
  scope names a cluster + namespace pattern **or** a Docker host; `SecretResolution.Denied` gets a Docker host
  overload; the 2a rule "only groups without scopes" is lifted.
- **Save and apply**: `secret_apply_items` gains a target kind (`cluster` / `docker_host`) and `docker_host_id`; the
  sequencer starts, per Docker host, the last successful apply of each Docker application using the changed secret
  (one active run per host already holds).
- **"Used by" lists** on the Secrets and Secret groups pages show Docker applications (2a only blocks the deletes and
  names them in the error).
- **Needs apply**: the application page shows "secrets changed since the last apply" (compare `secret_versions_json`
  with the current versions), like Kubernetes applications.
- Environments for Docker applications (placement rules naming a Docker host) and compose files from Git stay
  separate items of the Docker roadmap.
