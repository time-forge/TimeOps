# Database design

Schema of the TimeOps database, shared by every host (CLI, Api) and both providers (SQLite, Postgres).
Update this file with every new table, column or index. Conventions: [developer guide](developer-guide/conventions.md#database).

Scope of this version: **workspaces, credentials, servers**, **provisioning** (clusters, runs, logs, workspace profiles) and **users /
roles** (ASP.NET Core Identity).

## Decisions

| Topic | Decision |
|---|---|
| Tenancy | **Workspace is the tenant and the only tenancy level** (no organization; an installation is one team). Adding organizations later would be additive (`workspaces.organization_id`) because no data row references an organization. |
| Default workspace | Created on startup (after migrations) when the table is empty: `Default`, slug `default`. Idempotent; the unique slug protects concurrent starts. |
| Users | **ASP.NET Core Identity** tables (`users`, `roles`, `user_roles`, plus Identity's unused `user_claims`, `user_logins`, `user_tokens`, `role_claims`). Installation-level (no `workspace_id`). Every host requires login; the first user is created on the setup page. The only installation-wide role is `system admin`, seeded on startup; `admin` and `user` are roles in one workspace (`workspace_members`). |
| Identity timestamps | `users.lockout_end` stays Identity's `DateTimeOffset?` (written as UTC, never queried or sorted): the one exception to "UTC `DateTime` everywhere". |
| Secrets | Always through `ISecretProtector` (Encrypt/Decrypt with a scope = workspace id + purpose); today implemented with ASP.NET Data Protection. Ciphertext is versioned (`dp1:…`) so the algorithm can change without breaking stored rows. Only ciphertext is stored; secrets are never returned by the Api, except application YAML / values, which are user content shown in their editor (encrypted at rest only). Rows written before encryption (development databases only; never released) are not converted: they show as `sourceUnreadable` until pasted again. |
| Key ring | Stored in the database (`data_protection_keys`), **each key encrypted with the master key** (`Encryption:MasterKey`, never in the database; AES-256-GCM, `Infra/Security`). A database or backup alone decrypts nothing; restoring needs the same master key. Plain keys of databases from before the master key are encrypted on the first start with one (`KeyRingProtection`); a wrong master key stops the start. Backups must include this table (`docs/user-guide/backup.md`). Spec: `docs/superpowers/specs/2026-11-23-master-key-design.md`. |
| Terminology | **Server** = the managed machine (`host` = its address). **Step** (one idempotent action) → **Profile** (steps for one machine, e.g. `k3s-server`) → **Playbook** (profiles across machines in order, e.g. `k3s-cluster`). **Plan** = dry-run only. |
| Profiles, playbooks | YAML embedded in the code, not in the database. Every run stores a **snapshot** of what it executed. |
| Groups | None. A node's role in a cluster (`server`/`agent`) is the group; server labels come later. |
| Cluster membership | A server belongs to **at most one cluster**. |
| Run logs | Stored in the database in **chunks** (one row per ~1 s / 64 KB / step end), never one row per line. Configurable: `Provisioning:LogFlushMilliseconds` (default 1000, 100–10000), `Provisioning:LogChunkCharacters` (default 65536, 1024–131072 = `content` max length), `Provisioning:MaxLogBytes` (default 20 MiB; then `log_truncated`). `provision_runs` keeps only the log summary (`last_seq`, `log_bytes`, `log_truncated`). |
| History rows | Runs keep `server_id` **without a foreign key** plus a name/host snapshot, so history survives server deletion. |

## Multi-tenancy rules

- Every business table has `workspace_id`; every query filters by it; every Api route is scoped by it
  (`/api/v1/workspaces/{workspaceId}/...`). Installation-level tables (`users`, `data_protection_keys`, `api_tokens`, `api_token_workspaces`) have none.
- **Cross-workspace references are impossible in the database**: a child references its parent with a composite
  foreign key `(workspace_id, parent_id)` → parent alternate key `(workspace_id, id)`.
- **Every foreign key inside a workspace cascades**; "cannot delete while in use" rules (a server in a cluster, a
  cluster with applications, a credential a server uses) are checked by the services. Deleting a workspace runs its
  cascades one after the other, and Postgres checks a `RESTRICT` / `NO ACTION` key as soon as a parent row goes, before
  the child's own cascade from the workspace has run: such a key makes the workspace delete fail.

## ERD

```mermaid
erDiagram
    workspaces ||--o{ credentials : owns
    workspaces ||--o{ servers : owns
    workspaces ||--o{ clusters : owns
    workspaces ||--o{ provision_runs : owns
    workspaces ||--o{ provision_profiles : owns
    credentials ||--o{ servers : authenticates
    servers ||--o{ server_metric_samples : "metrics history"
    clusters ||--o{ cluster_nodes : has
    workspaces ||--o{ applications : owns
    clusters ||--o{ applications : "runs (delete refused by the service)"
    workspaces ||--o{ application_runs : owns
    applications |o--o{ application_runs : "run history (no FK)"
    application_runs ||--o{ application_run_logs : "log chunks"
    workspaces ||--o{ docker_hosts : owns
    workspaces ||--o{ settings : "workspace sections (cascade); installation rows have none"
    servers ||--o| docker_hosts : "runs Docker for (delete refused by the service)"
    docker_hosts ||--o{ docker_applications : "runs (delete refused by the service)"
    docker_hosts ||--o{ base_domains : "wildcard points at (cascade)"
    clusters ||--o{ base_domains : "later: wildcard points at the ingress (cascade)"
    workspaces ||--o{ docker_application_runs : owns
    docker_applications |o--o{ docker_application_runs : "run history (no FK)"
    docker_application_runs ||--o{ docker_application_run_logs : "log chunks"
    workspaces ||--o{ build_runs : owns
    build_runs ||--o{ build_run_logs : "log chunks"
    workspaces ||--o{ pipelines : owns
    pipelines ||--o{ pipeline_runs : "runs (cascade)"
    pipeline_runs ||--o{ pipeline_run_steps : "steps (cascade)"
    docker_applications ||--o{ docker_app_variable_groups : "attaches, ordered"
    docker_applications ||--o{ docker_application_domains : "routes (proxy of its host)"
    variable_groups ||--o{ docker_app_variable_groups : "attached to (service refuses delete)"
    workspaces ||--o{ variable_groups : "owns (default group id = workspace id)"
    variable_groups ||--o{ variable_group_scopes : "where it can be used"
    clusters |o--o{ variable_group_scopes : "named by (service refuses the delete)"
    variable_groups ||--o{ workspace_secrets : "holds (service refuses delete while not empty)"
    variable_groups ||--o{ workspace_variables : "holds (service refuses delete while not empty)"
    applications ||--o{ app_variable_groups : "attaches, ordered"
    variable_groups ||--o{ app_variable_groups : "attached to (service refuses delete)"
    workspaces ||--o{ workspace_secrets : owns
    workspaces ||--o{ workspace_variables : owns
    workspaces ||--o{ source_repositories : "connects (Git)"
    source_repositories |o--o{ applications : "Git source of (delete refused while used)"
    credentials |o--o{ source_repositories : "logs in (delete refused while used)"
    workspaces ||--o{ environments : "stages (dev, prod…)"
    environments ||--o{ environment_rules : "where it applies"
    clusters |o--o{ environment_rules : "named by (cascade)"
    docker_hosts |o--o{ environment_rules : "named by (cascade)"
    environments |o--o{ applications : "labels (SET NULL on delete)"
    environments |o--o{ docker_applications : "labels (SET NULL on delete)"
    environments |o--o{ variable_group_scopes : "named by (service refuses the delete)"
    workspace_secrets |o--o{ apply_items : "save and apply queue"
    workspace_variables |o--o{ apply_items : "save and apply queue"
    applications |o--o{ apply_items : "re-applied (no FK)"
    servers ||--o| cluster_nodes : "member of (max one cluster)"
    clusters |o--o{ provision_runs : "run history"
    provision_runs ||--o{ provision_run_servers : "recap per server (planned)"
    provision_runs ||--o{ provision_run_steps : "step results (today: directly per run)"
    provision_run_servers ||--o{ provision_run_steps : "step results (planned)"
    provision_runs ||--o{ provision_run_logs : "log chunks"
    provision_run_steps |o--o{ provision_run_logs : "output of"
    users ||--o{ user_roles : has
    users ||--o| user_two_factor : "authenticator app (cascade)"
    users ||--o{ user_recovery_codes : "has (cascade)"
    roles ||--o{ user_roles : "granted by"
    workspaces ||--o{ workspace_members : "has (cascade)"
    users ||--o{ workspace_members : "member of (cascade)"
    roles ||--o{ workspace_members : "role there (restrict)"
    roles ||--o{ role_permissions : "grants (cascade)"
    users ||--o{ api_tokens : "owns (cascade)"
    api_tokens ||--o{ api_token_workspaces : "selected workspaces (empty = all)"
    workspaces ||--o{ api_token_workspaces : "selected by (cascade: link only)"
    workspaces ||--o{ outbox_messages : "queues (route sync, ...)"

    workspaces {
        uuid id PK
        string name
        string slug UK
        string description "nullable"
    }

    credentials {
        uuid id PK
        uuid workspace_id FK
        string name "nullable; UK per workspace; null = private"
        string type "username_password | ssh_key | token"
        string source "imported | generated"
        string public_key "nullable; generated only"
        string secret_ciphertext "encrypted JSON"
        string key_algorithm "nullable"
        string key_fingerprint "nullable"
        string description "nullable"
        string username "nullable"
        datetime last_used_at "nullable"
    }

    servers {
        uuid id PK
        uuid workspace_id FK
        string name "UK per workspace"
        string host
        int port
        string username
        uuid credential_id FK
        string host_key_algorithm
        string host_key_fingerprint
        datetime host_key_trusted_at
        string status "unverified | ready | warning | unreachable"
        string status_reason "nullable"
        string facts_json "nullable"
        datetime facts_gathered_at "nullable"
        string latest_metrics_json "nullable"
        datetime latest_metrics_at "nullable"
        datetime last_connected_at "nullable"
        uuid connection_version "concurrency token"
    }

    server_metric_samples {
        uuid id PK
        uuid workspace_id FK
        uuid server_id FK
        datetime sampled_at
        double cpu_percent
        double load1
        double load5
        double load15
        bigint memory_used_bytes
        bigint memory_total_bytes
        bigint disk_used_bytes
        bigint disk_total_bytes
        bigint uptime_seconds
    }

    variable_groups {
        uuid id PK "default group: = workspace id"
        uuid workspace_id FK
        string name "lowercase slug, <= 63; UK per workspace; never renamed"
        string description "nullable, <= 500"
        string provider "timeops"
    }
    variable_group_scopes {
        uuid id PK
        uuid workspace_id FK
        uuid group_id FK
        uuid cluster_id FK "nullable = any cluster"
        string namespace_pattern "<= 63; '*' wildcard, anchored"
        uuid environment_id FK "nullable = any environment"
    }
    environments {
        uuid id PK
        uuid workspace_id FK
        string name "<= 100, free text"
        string normalized_name "trimmed, lower; UK per workspace"
        string description "nullable, <= 500"
        string color "theme tone or #rrggbb"
        bool protected
        int sort_order
    }
    environment_rules {
        uuid id PK
        uuid workspace_id FK
        uuid environment_id FK
        string target "cluster | docker_host"
        uuid cluster_id FK "nullable = any cluster"
        uuid docker_host_id FK "nullable = any Docker host"
        string namespace_pattern "<= 63; * for docker_host"
        string mode "default | only"
    }
    app_variable_groups {
        uuid id PK
        uuid workspace_id FK
        uuid app_id FK
        uuid group_id FK
        int position "0 = first; the last wins"
    }
    workspace_secrets {
        uuid id PK
        uuid workspace_id FK
        uuid group_id FK
        string name "UPPER_SNAKE_CASE, <= 100; UK per group"
        string description "nullable, <= 500"
        string value_ciphertext "ISecretProtector, purpose workspace-secret"
        int version "starts at 1, +1 per value change"
    }
    workspace_variables {
        uuid id PK
        uuid workspace_id FK
        uuid group_id FK
        string name "UPPER_SNAKE_CASE, <= 100; UK per group"
        string description "nullable, <= 500"
        string value "plain text, <= 4000"
    }
    apply_items {
        uuid id PK
        uuid workspace_id FK
        uuid secret_id FK "nullable; exactly one of secret_id, variable_id"
        uuid variable_id FK "nullable"
        uuid app_id "no FK"
        uuid cluster_id "no FK"
        uuid from_run_id "no FK"
        int order
        string status "pending | started | skipped"
        uuid run_id "nullable"
        string reason "nullable, <= 500"
    }
    applications {
        uuid id PK
        uuid workspace_id FK
        uuid cluster_id FK
        string name "DNS-1123, <= 53; UK per cluster + namespace"
        string namespace "DNS label"
        string source_type "helm_repo | oci | yaml"
        string repo_url "nullable"
        string chart "nullable"
        string version "nullable; required for charts"
        string yaml_ciphertext "nullable; encrypted yaml source"
        string values_ciphertext "nullable; encrypted helm values"
        bool adopt_existing
        bool overwrite_secrets
        int timeout_seconds
        int revision
        string inventory_json
        int inventory_count
        uuid last_run_id "nullable, no FK"
        datetime last_applied_at "nullable"
    }

    application_runs {
        uuid id PK
        uuid workspace_id FK
        uuid app_id "no FK"
        uuid cluster_id "lock scope"
        string app_name "snapshot"
        string namespace "snapshot"
        string mode "plan | apply | uninstall"
        string source_type "snapshot"
        string values_ciphertext "snapshot, encrypted"
        string yaml_ciphertext "snapshot, encrypted"
        string status
        string owner_id "nullable"
        datetime lease_expires_at "nullable"
        int revision "nullable"
        string steps_json "nullable"
        string objects_json "nullable"
    }

    application_run_logs {
        uuid id PK
        uuid workspace_id FK
        uuid run_id FK
        uuid step_id "nullable; id in steps_json"
        bigint seq_from
        bigint seq_to
        string content
    }

    docker_hosts {
        uuid id PK
        uuid workspace_id FK
        string name "<= 100; UK per workspace"
        uuid server_id FK "UK per workspace (one host per server)"
        string kind "standalone"
        string docker_version "nullable; last check"
        string compose_version "nullable; last check"
        bool uses_sudo
        datetime checked_at "nullable"
        string check_error "nullable"
        string public_ipv4 "nullable; DNS target"
        string public_ipv6 "nullable"
        string route_sync_owner "nullable; route sync lease"
        datetime route_sync_lease_expires_at "nullable"
    }

    settings {
        uuid id PK
        uuid workspace_id FK "nullable; null = installation-wide"
        string key "<= 100; UK per scope"
        string value "<= 16000; JSON of the section"
        uuid change_token "concurrency token"
    }

    security_rules {
        uuid id PK
        string name "<= 100"
        string normalized_name UK "<= 100"
        string system_key UK "nullable; set = brought by TimeOps"
        string kind "rate_limit"
        string action "block | log"
        int position
        bool enabled
        string conditions "nullable; <= 8000; JSON"
        int permit_limit "nullable"
        int window_seconds "nullable"
        uuid change_token "concurrency token"
    }

    base_domains {
        uuid id PK
        uuid workspace_id "part of the target FKs"
        uuid docker_host_id FK "nullable; exactly one target"
        uuid cluster_id FK "nullable; later"
        string name "<= 189; UK per target"
        bool is_default
        string dns_status
        string dns_addresses "nullable; JSON"
        datetime dns_checked_at "nullable"
    }

    docker_applications {
        uuid id PK
        uuid workspace_id FK
        uuid docker_host_id FK
        uuid environment_id FK "nullable; SET NULL"
        string name "DNS label <= 63; UK per host"
        string compose_project "name + random suffix; UK per host"
        string compose_ciphertext "encrypted compose file"
        int timeout_seconds
        int revision
        bool deployed
        uuid last_run_id "nullable, no FK"
        datetime last_applied_at "nullable"
        int config_version "increments on save"
        int applied_config_version "nullable: version of the last apply"
        string containers_json "last seen containers"
        datetime containers_at "nullable"
        string secret_refs_json "names the compose file references"
        string variable_refs_json "names the compose file references"
        string template "nullable: built-in template name"
        int template_version "nullable"
        string inputs_json "template inputs (non-secret)"
        string template_secrets_json "secret input -> referenced secret name"
        string template_values_ciphertext "nullable: stored secret inputs"
        int memory_limit_mib "nullable: template apps"
        int cpu_limit_millicores "nullable: template apps"
        int memory_reservation_mib "nullable: template apps"
        int memory_swap_mib "nullable: template apps"
        int cpu_shares "nullable: template apps"
        string cpuset "nullable: template apps"
        string role "app | proxy (one proxy per host) | instance (TimeOps itself)"
    }

    docker_application_domains {
        uuid id PK
        uuid workspace_id FK
        uuid docker_app_id FK
        uuid docker_host_id "copied from the app; UK (host, hostname, path)"
        string hostname "<= 253, lowercase punycode"
        string path "<= 200, default /"
        bool strip_path
        string service "compose service"
        int port "container port"
        bool https
        bool hsts
        uuid redirect_to_id "nullable: another domain of the app"
        bool generated "sslip.io"
        string dns_status
        string dns_addresses "JSON list"
        string route_status
        string route_error "nullable"
        string cert_status
        string cert_issuer "nullable"
        string cert_error "nullable"
        uuid change_token "concurrency token"
    }

    docker_app_variable_groups {
        uuid id PK
        uuid workspace_id FK
        uuid docker_app_id FK
        uuid group_id FK
        int position "0 = first; the last wins"
    }

    docker_application_runs {
        uuid id PK
        uuid workspace_id FK
        uuid app_id "no FK"
        uuid docker_host_id "lock scope, no FK"
        string app_name
        string compose_project "snapshot"
        string mode "plan | apply | uninstall"
        string compose_ciphertext "snapshot"
        int timeout_seconds
        string status
        string owner_id "nullable"
        datetime lease_expires_at "nullable"
        int revision "nullable"
        string steps_json "nullable"
        string containers_json "nullable"
        string changes_json "nullable; dry-run result"
        string variable_group_ids_json "snapshot"
        string secret_versions_json "nullable; names and versions"
        string variable_values_json "nullable; names and values"
    }

    docker_application_run_logs {
        uuid id PK
        uuid workspace_id FK
        uuid run_id FK
        uuid step_id "nullable; id in steps_json"
        bigint seq_from
        bigint seq_to
        string content
    }

    build_runs {
        uuid id PK
        uuid workspace_id FK
        string source_kind "repository | path"
        string build_method "dockerfile"
        uuid repository_id "nullable, no FK"
        string repository_name "snapshot"
        string revision "nullable"
        string source_path "nullable"
        uuid docker_host_id "lock scope, no FK"
        string docker_host_name "snapshot"
        string image_name
        string image_tag "nullable; asked"
        string built_tag "nullable; used"
        string commit_sha "nullable"
        string image_id "nullable"
        uuid rebuild_of_id "nullable"
        string status
        string owner_id "nullable"
        datetime lease_expires_at "nullable"
        string steps_json "nullable"
    }

    pipelines {
        uuid id PK
        uuid workspace_id FK
        string name "unique per workspace"
        string yaml
        int last_run_number
    }

    pipeline_runs {
        uuid id PK
        uuid workspace_id FK
        uuid pipeline_id FK
        string pipeline_name "snapshot"
        int number "unique per pipeline"
        string tag
        string yaml "snapshot"
        uuid docker_host_id "no FK"
        string docker_host_name "snapshot"
        string commits_json
        uuid deploy_of_run_id "nullable, no FK"
        string approved_environments_json "nullable"
        string status
        string owner_id "nullable"
        datetime lease_expires_at "nullable"
    }

    pipeline_run_steps {
        uuid id PK
        uuid workspace_id FK
        uuid run_id FK
        int sequence
        string name
        string type "build | deploy"
        string status
        string children_json "build and Docker app run ids, no FK"
    }

    build_run_logs {
        uuid id PK
        uuid workspace_id FK
        uuid run_id FK
        uuid step_id "nullable; id in steps_json"
        bigint seq_from
        bigint seq_to
        string content
    }

    clusters {
        uuid id PK
        uuid workspace_id FK
        string name "UK per workspace"
        string source "server | kubeconfig"
        string kubeconfig_ciphertext "nullable; encrypted"
        string api_server "nullable"
        string context_name "nullable"
        bool insecure_tls
        string kube_version "nullable; last check"
        int node_count
        string status "unknown | ready | unreachable"
        string status_reason "nullable"
        datetime last_checked_at "nullable"
    }

    cluster_nodes {
        uuid id PK
        uuid workspace_id FK
        uuid cluster_id FK
        uuid server_id FK "UK per workspace"
        string role "server | agent"
    }

    provision_runs {
        uuid id PK
        uuid workspace_id FK
        uuid cluster_id FK "nullable"
        uuid server_id "nullable, no FK (today: required)"
        string server_name "snapshot"
        string server_host "snapshot"
        string playbook "planned"
        string profile
        string profile_hash
        string action "planned; apply | upgrade | uninstall"
        bool check_mode "true = plan"
        string inputs_json "sensitive values masked"
        string spec_snapshot_json "planned"
        int step_count
        string status "queued | running | succeeded | failed | cancelled | interrupted"
        string trigger "user | retry"
        string triggered_by
        string owner_id "nullable"
        datetime lease_expires_at "nullable"
        datetime queued_at
        datetime started_at "nullable"
        datetime finished_at "nullable"
        int count_ok
        int count_changed
        int count_failed
        int count_skipped
        int count_unreachable "planned"
        string error_message "nullable"
        bigint log_bytes
        bool log_truncated
        bigint last_seq
        string profile_yaml "YAML snapshot"
        uuid profile_id "nullable, no FK"
        string source_template "nullable"
    }

    provision_profiles {
        uuid id PK
        uuid workspace_id FK
        string name "UK per workspace"
        string description
        string yaml
        string content_hash
        string source_template "nullable"
    }

    provision_run_servers {
        uuid id PK
        uuid workspace_id FK
        uuid run_id FK
        uuid server_id "no FK"
        string server_name "snapshot"
        string server_host "snapshot"
        string role "nullable; server | agent"
        string status "pending | running | ok | changed | failed | unreachable | skipped"
        int count_ok
        int count_changed
        int count_failed
        int count_skipped
        datetime started_at "nullable"
        datetime finished_at "nullable"
    }

    provision_run_steps {
        uuid id PK
        uuid workspace_id FK
        uuid run_id FK
        uuid run_server_id FK "planned"
        int sequence
        string profile "planned"
        string step_key
        string name
        string status "running | ok | changed | failed | skipped"
        string message "nullable, masked"
        datetime started_at
        datetime finished_at "nullable"
        int duration_ms "nullable"
    }

    provision_run_logs {
        uuid id PK
        uuid workspace_id FK
        uuid run_id FK
        uuid run_server_id "planned; nullable, no FK"
        uuid step_id "nullable, no FK"
        bigint seq_from
        bigint seq_to
        string content "masked lines"
        datetime created_at
    }

    data_protection_keys {
        int id PK
        string friendly_name "nullable"
        string xml "nullable"
    }

    users {
        uuid id PK
        string user_name "= email"
        string normalized_user_name UK
        string email
        string normalized_email UK
        string password_hash "nullable"
        string security_stamp
        int access_failed_count
        datetime lockout_end "nullable"
        datetime locked_at "nullable"
        bool two_factor_enabled
        datetime created_at
    }

    user_two_factor {
        uuid user_id PK
        string key_ciphertext "nullable"
        bigint last_used_step "nullable"
        datetime enabled_at "nullable"
        string pending_key_ciphertext "nullable"
        datetime pending_expires_at "nullable"
    }

    user_recovery_codes {
        uuid user_id PK
        string code_hash PK
        datetime used_at "nullable"
    }

    roles {
        uuid id PK
        string name
        string normalized_name UK
    }

    user_roles {
        uuid user_id PK
        uuid role_id PK
    }

    workspace_members {
        uuid id PK
        uuid workspace_id FK
        uuid user_id FK
        uuid role_id FK "admin | user"
        datetime created_at
    }

    role_permissions {
        uuid role_id PK
        string permission PK "e.g. apps.deploy"
    }

    outbox_messages {
        uuid id PK
        uuid workspace_id FK
        string type "e.g. docker.route_sync"
        uuid aggregate_id "no FK: what the type reconciles"
        string status "pending | processing | processed | failed"
        datetime occurred_at
        datetime next_attempt_at
        int attempts
        string locked_by "nullable; claim token"
        datetime locked_until "nullable; the lease"
        datetime processed_at "nullable"
        string error "nullable"
    }

    app_health {
        uuid id PK
        uuid workspace_id FK
        string kind "cluster_application | docker_application"
        uuid app_id "no FK: id in the table kind names"
        string state
        string reason
        string message "nullable"
        string metadata_json "nullable; names only"
        datetime checked_at
        datetime changed_at
        int consecutive_failures
    }

    audit_events {
        uuid id PK
        uuid workspace_id "nullable; no FK"
        datetime occurred_at
        string category
        string action
        string outcome
        uuid actor_user_id "nullable"
        string actor_name
        uuid cluster_id "nullable; no FK"
        string target_type
        string target_key
        string target_name
        string details "nullable; JSON, no values"
        string trace_id "nullable"
    }
```

## Tables

Logical types: `uuid` → Postgres `uuid` / SQLite `TEXT`; `datetime` → UTC `DateTime` (Postgres
`timestamp with time zone` / SQLite ISO 8601 `TEXT`, sortable); `bool` → `boolean` / `INTEGER`; `bigint` →
`bigint` / `INTEGER`; `string(N)` → Postgres `character varying(N)` / SQLite `TEXT`. **Every string column has a
max length** (constant on the entity, used by EF, the validator and the entity guard, because SQLite does not
enforce it); there are no unbounded columns, JSON and ciphertext included. Enums are lowercase strings. IDs are
`Guid.CreateVersion7()`.

**Audit columns** (`created_at`, `created_by`, `updated_at`, `updated_by`) are on the aggregate roots: `workspaces`,
`credentials`, `servers`, `clusters`, `cluster_nodes`, `provision_runs`. Run children (`provision_run_servers`,
`provision_run_steps`, `provision_run_logs`) carry only the timestamps they need.

### `workspaces`

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `name` | string(200) | no | Display name, editable |
| `slug` | string(100) | no | Unique, `^[a-z][a-z0-9-]{0,62}$`, used in URLs/CLI |
| `description` | string(1000) | yes | |

### `credentials`

The workspace **credential library** (`docs/superpowers/specs/2026-11-13-credentials-design.md`): login secrets that
servers and Git repositories pick (later registries, webhooks). Kinds: `username_password` and `ssh_key` (servers),
`token` and `username_password` (Git over HTTPS). Every server references one. A credential entered in the server
form without a name is **private** to that server: hidden from the library and deleted with its last server. Named
credentials (and the TimeOps key) are the library: managed on the Credentials page, kept when their users go;
deleting one in use is refused (409 `CREDENTIAL_IN_USE`).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `name` | string(200) | yes | Unique per workspace when set; null = private |
| `type` | string(20) | no | `username_password` \| `ssh_key` \| `token` (`password` before migration `CredentialLibrary`, renamed by it) |
| `source` | string(20) | no | `imported` (entered by the user) \| `generated` (the workspace's **TimeOps key**, at most one per workspace) |
| `public_key` | string(1000) | yes | `generated` only: `ssh-ed25519 AAAA… timeops-<id>` (shown with the install command) |
| `secret_ciphertext` | string(16000) | no | `ISecretProtector` (`dp1:…`, scope = workspace + `credential`) of `{ password }`, `{ privateKey, passphrase }` or `{ token }` |
| `key_algorithm` | string(20) | yes | `ssh_key` only: `ed25519` \| `rsa` \| `ecdsa` |
| `key_fingerprint` | string(100) | yes | `ssh_key` only, public key `SHA256:…`; shown instead of the secret |
| `description` | string(500) | yes | Library credentials: what it is for |
| `username` | string(200) | yes | Library `username_password` (required) and `token` (optional; null = the Git host's default). Servers keep their own login user in `servers.username` |
| `last_used_at` | datetime | yes | Updated on a successful connection |
| audit columns | | | |

Planned: rotation audit, key rotation for the workspace key. A credential is deleted only by the server service, once no
server uses it (the FK from `servers` cascades only so that deleting a workspace works on Postgres).

### `servers`

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `name` | string(200) | no | Unique per workspace |
| `host` | string(255) | no | IP or DNS name |
| `port` | int | no | Default 22 |
| `username` | string(100) | no | SSH user |
| `credential_id` | uuid | no | Composite FK → `credentials`, cascade in the database only (workspace delete on Postgres); the service deletes a credential only when no server uses it |
| `host_key_algorithm` | string(50) | no | Pinned host key, e.g. `ssh-ed25519` |
| `host_key_fingerprint` | string(100) | no | `SHA256:…`; any other key is refused until the user trusts it (edit) |
| `host_key_trusted_at` | datetime | no | When the user confirmed the current key |
| `status` | string(20) | no | `unverified` (saved, not sampled) → `ready` \| `warning` (other distribution, host key changed, unreadable metrics) \| `unreachable` |
| `status_reason` | string(1000) | yes | |
| `facts_json` | string(32000) | yes | `{ hostname, os, osId, osVersion, kernel, arch, cpuModel, cpuCores, memoryTotalBytes, diskTotalBytes, k3sVersion, dockerVersion, disks: [{ name, sizeBytes, kind, model, mountPoint, fsType, partitions: [{ name, sizeBytes, mountPoint, fsType }] }] }` (`osId` from `/etc/os-release`, decides supported/unsupported; values ≤ 200 chars, ≤ 32 disks/partitions) |
| `facts_gathered_at` | datetime | yes | On create/update (test connection) |
| `latest_metrics_json` | string(16000) | yes | Last sample's values incl. `filesystems: [{ mountPoint, device, fsType, totalBytes, usedBytes }]` (≤ 32), for the list without a join |
| `latest_metrics_at` | datetime | yes | |
| `last_connected_at` | datetime | yes | |
| `connection_version` | uuid | no | Concurrency token, new value when host/port/user/credential/trusted key change: a monitoring sample taken against the previous connection is discarded |
| audit columns | | | |

Planned: `become_method` / sudo secret, preflight results, labels, jump hosts.

### `server_metric_samples`

Metrics history of a server, written by the monitoring worker every `Monitoring:SampleIntervalSeconds` (default
30 s) and deleted after `Monitoring:RetentionMinutes` (default 60). Composite FK `(workspace_id, server_id)` →
`servers`, cascade delete. Columns: `sampled_at`, `cpu_percent`, `load1/5/15`, `memory_used_bytes`,
`memory_total_bytes`, `disk_used_bytes`, `disk_total_bytes`, `uptime_seconds`.

### `clusters`

**Implemented (2026-11-10, Kubernetes deploy + kubeconfig import):** a cluster is created **from a k3s server**
(`source = server`, one `server` node; the kubeconfig is **not stored**: each run reads it from the node over SSH and
reaches the API through an SSH tunnel) or **imported from a pasted kubeconfig** (`source = kubeconfig`, no nodes; the
kubeconfig is stored encrypted and the API is reached directly).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `name` | string(100) | no | Unique per workspace |
| `kube_version` | string(100) | yes | API server `gitVersion` from the last check (e.g. `v1.33.1+k3s1`) |
| `node_count` | int | no | Server clusters: TimeOps nodes; imported: nodes the API listed at the last check |
| `source` | string(20) | no | `server` (created from a TimeOps server; SSH tunnel, kubeconfig never stored) \| `kubeconfig` (imported) |
| `kubeconfig_ciphertext` | string(64000) | yes | The kubeconfig (≤ 32000 UTF-8 bytes) through `ISecretProtector` (purpose `kubeconfig`); never returned. Imported: the pasted one. Server clusters: the node's k3s kubeconfig read over SSH (create, refresh credentials); null for clusters created before 2026-11-11 until first use (backfill) |
| `api_server` | string(500) | yes | API URL replacing the kubeconfig's server. Imported: given by the user (required for a loopback address). Server clusters: `https://<node host>:6443` |
| `context_name` | string(253) | yes | The kubeconfig context used |
| `insecure_tls` | bool | no | The kubeconfig disables TLS verification (shown as a warning) |
| `status` | string(20) | no | `unknown` \| `ready` \| `unreachable` |
| `status_reason` | string(1000) | yes | |
| `last_checked_at` | datetime | yes | |
| audit columns | | | `created_by/at`, `updated_by/at` |

Cannot be deleted while applications exist (409 `CLUSTER_HAS_APPLICATIONS`, checked by the service; the FK from `applications` cascades only so that deleting a workspace works on Postgres).

**Planned** (provisioned clusters, roadmap 5.7): `distribution` (`k3s | k8s`), pinned `version`, a third `source`
value for clusters TimeOps provisions, `datastore`, `spec_json` (32000), richer statuses
(`pending | provisioning | degraded | error`), `last_run_id`, `last_applied_at`.

### `cluster_nodes`

Which server is in which cluster, with which role.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | |
| `cluster_id` | uuid | no | Composite FK → `clusters`, cascade delete |
| `server_id` | uuid | no | Composite FK → `servers`, cascade in the database only (workspace delete on Postgres); a server in a cluster cannot be deleted (409 `SERVER_IN_CLUSTER`, checked by the service); unique per workspace |
| `role` | string(20) | no | `server` \| `agent` (v1: one `server` node) |

Planned: `status` (`pending | joined | failed | removing`), `joined_at`.

### `applications`

An application (the usual GitOps term; C# `App`): a Helm chart or plain YAML installed into one namespace of one cluster.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `cluster_id` | uuid | no | Composite FK → `clusters`, cascade in the database only (workspace delete on Postgres); the cluster delete answers 409 `CLUSTER_HAS_APPLICATIONS` first |
| `environment_id` | uuid | yes | Its stage. **Single-column** FK → `environments.id`, `ON DELETE SET NULL` (deleting an environment keeps its applications, unlabelled; a composite key cannot null one column). The service checks the environment is in the same workspace |
| `name` | string(53) | no | DNS-1123 label (Helm release name); unique per `(cluster, namespace)`; never changes |
| `namespace` | string(63) | no | DNS label; never changes |
| `source_type` | string(20) | no | `helm_repo` \| `oci` \| `yaml` |
| `repo_url` | string(500) | yes | Chart sources: `https://…` repo or `oci://…` reference |
| `chart` | string(200) | yes | `helm_repo` (required), `oci` (optional) |
| `version` | string(100) | yes | Required for chart sources (no "latest") |
| `yaml_ciphertext` | string(90000) | yes | `yaml` source (≤ 64000 UTF-8 bytes) through `ISecretProtector` (purpose `app-yaml`); decrypted for the UI and the renderer only |
| `values_ciphertext` | string(90000) | yes | Helm values (≤ 64000 UTF-8 bytes) through `ISecretProtector` (purpose `app-values`); never logged |
| `adopt_existing` | bool | no | Take over unmanaged objects instead of reporting a conflict |
| `overwrite_secrets` | bool | no | Apply rendered Secret data as is (default: existing keys keep the cluster's value) |
| `timeout_seconds` | int | no | Health wait, 30–3600 (default 300) |
| `revision` | int | no | Increments on each successful apply |
| `inventory_json` | string(256000) | no | Objects TimeOps owns (`apiVersion`, `kind`, `namespace`, `name`): prune / uninstall set |
| `inventory_count` | int | no | Delete is allowed only at 0 (before any apply or after uninstall), else `?forget=true` |
| `secret_refs_json` | string(4000) | no | JSON list of the workspace secret names the source and the managed Secret reference (names, not values; at most 100, checked on save); default `[]` |
| `rendered_secret_refs_json` | string(4000) | no | JSON list of the names the rendered manifests referenced (a chart's own values or templates), written by each successful apply, kept by saves (a name the source drops stays in use while the deployed chart reads it); default `[]` |
| `variable_refs_json` | string(4000) | no | JSON list of the workspace variable names the source references (at most 100, checked on save); default `[]` |
| `rendered_variable_refs_json` | string(4000) | no | As `rendered_secret_refs_json`, for variables; default `[]` |
| `managed_secret_name` | string(253) | yes | Secret TimeOps renders into the namespace from `managed_secret_keys_json` |
| `managed_secret_keys_json` | string(4000) | no | JSON list of workspace secret names it holds (keys = names); default `[]` |
| `last_run_id` | uuid | yes | Plain column (no FK) |
| `last_applied_at` | datetime | yes | |
| audit columns | | | |
| `source_repository_id` | uuid | yes | Git source: `(workspace_id, source_repository_id)` FK → `source_repositories`, cascade for workspace deletion (the service refuses to delete a repository in use: `SOURCE_REPOSITORY_IN_USE`) |
| `source_path` | string(500) | yes | Git source: directory in the repository (null = root) |
| `source_revision` | string(255) | yes | Git source: branch, tag, ref or full SHA every run fetches (default `HEAD`) |
| `value_files_json` | string(4000) | no | Git source: JSON list of value files relative to the path (default `[]`) |

### `application_runs`

One plan / apply / uninstall. Same lease/owner/interrupted rules as `provision_runs` ([conventions](developer-guide/conventions.md#runs-and-background-work)). No FK
to `applications`: history survives an application's deletion (`app_name`, `namespace` are snapshots). The run
executes its **snapshot** of the source (`source_type`, `repo_url`, `chart`, `version`, `values_ciphertext`,
`yaml_ciphertext`: the application's ciphertext copied as is, same bounds as `applications`), so editing the application while a run is queued is safe; "run again from run X" reuses it.

Other columns: `workspace_id` (FK, cascade), `app_id`, `cluster_id` (lock scope), `mode` (`plan | apply | uninstall`),
`status` (`queued | running | succeeded | failed | cancelled | interrupted`), `triggered_by` (500), `owner_id` (200),
`lease_expires_at`, `queued_at`, `started_at`, `finished_at`, `revision` (written by a successful apply),
`count_created/updated/unchanged/conflict/pruned/failed`, `error_message` (4000), `steps_json` (32000: the fixed steps
Connect, Render, Plan, Apply, Wait for health, Prune — uninstall: Connect, Delete, Wait for deletion — with status and
message), `objects_json` (256000: per-object action and changed field paths, never values), `log_bytes`,
`log_truncated`, `last_seq`, `managed_secret_name` / `managed_secret_keys_json` (snapshot), `variable_group_ids_json`
(1000: ordered JSON list of the attached variable groups, snapshot; `[]` = the default group, runs from before secret
groups), `variable_values_json` (3000000, nullable: JSON variable name → `{ group, value }` this run applied; variables are not secret),
`secret_versions_json` (20000: JSON secret name → `{ group, version }` this run applied, up to 100 names; runs
from before variable groups hold name → version, read as the default group; values are resolved at execution and never
stored), `warnings_json` (8000: JSON list, e.g. a secret value rendered outside a
Secret; names only), audit columns.

Git runs also snapshot `source_repository_id`, `source_path`, `source_revision`, `value_files_json` (as on
`applications`; a run started from another run pins `source_revision` to that run's commit) and record what Fetch
source checked out: `commit_sha` (64), `commit_ref` (255), `commit_subject` (200). `configured_revision` (255,
nullable) is the revision the configuration asked for: the application's own (`HEAD`, a branch, a tag) for a run
started from the application, an apply from a plan, a run again of the current apply and a secret's "save and apply";
the pinned commit for a rollback to an older run. "Source changed" compares the application's `source_revision` with
the last successful apply's `configured_revision` (`AppSourceChanges`), so a pinned commit alone never marks a Git
application out of sync. Null for other sources and for runs from before the column (then a pinned commit counts as
the application's revision).

### `docker_hosts`

A deploy target for Docker applications: a server running Docker
(`docs/superpowers/specs/2026-12-04-docker-target-design.md`). Reached over the server's SSH session; nothing is
installed on it (agentless).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `name` | string(100) | no | Unique per workspace (default: the server's name) |
| `server_id` | uuid | no | Composite FK → `servers`, cascade in the database only (workspace delete on Postgres); the server delete answers 409 `SERVER_HAS_DOCKER_HOST` first. One host per server |
| `kind` | string | no | `standalone` (`swarm` later) |
| `docker_version`, `compose_version` | string(100) | yes | From the last successful check |
| `uses_sudo` | bool | no | The login user reaches the daemon only through `sudo -n` |
| `checked_at` | datetime | yes | Last check (create, "Check") |
| `check_error` | string(1000) | yes | Why the last check failed; null after a success |
| `public_ipv4` | string(15) | yes | The address DNS records of the host's domains must point to (detected from the host through a public echo service, or set by hand); DNS check and sslip.io names (`docs/superpowers/specs/2026-12-05-docker-domains-design.md`) |
| `public_ipv6` | string(45) | yes | Same, IPv6 |
| `route_sync_owner` | string(200) | yes | Lease of the route sync on this host (`DockerRouteSyncHandler`, owner = the outbox claim token): one sync writes the proxy's files at a time |
| `route_sync_lease_expires_at` | datetime | yes | The lease ends; another instance may claim the host after it |
| audit columns | | | |

### `docker_applications`

A Docker Compose project on a Docker host (C# `DockerApp`).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `docker_host_id` | uuid | no | Composite FK → `docker_hosts`, cascade in the database only; the host delete answers 409 `DOCKER_HOST_HAS_APPLICATIONS` first |
| `environment_id` | uuid | yes | Its stage, like `applications.environment_id`: **single-column** FK → `environments.id`, `ON DELETE SET NULL`; the service checks the workspace and the Docker host's rules. Always null for system applications (spec `2026-12-09-docker-app-environments-design.md`) |
| `name` | string(63) | no | DNS label; unique per host; never changes. The alias on the shared network and the route file name |
| `compose_project` | string(63) | no | The compose project on the host (`docker compose -p`, `~/.timeops/docker/<project>`, containers, volumes): the name plus `-` and 6 random `[a-z0-9]` (`DockerApp.NewComposeProject`), so a new application never starts on a deleted one's volumes; system applications and rows older than 2026-12-09 = the name. Unique per host `(docker_host_id, compose_project)`; never changes (spec `2026-12-09-docker-compose-project-names-design.md`) |
| `compose_ciphertext` | string(90000) | no | The compose file (≤ 64000 UTF-8 bytes) through `ISecretProtector` (purpose `docker-compose`); decrypted for the UI and the run's script only |
| `timeout_seconds` | int | no | `compose up --wait` timeout, 30–3600 (default 300) |
| `revision` | int | no | Increments on each successful apply |
| `deployed` | bool | no | True after a successful apply, false after a successful uninstall; delete needs false or `?forget=true` |
| `last_run_id` | uuid | yes | Plain column (no FK) |
| `last_applied_at` | datetime | yes | |
| `config_version` | int | no | Increments on every save (compose, inputs, timeout, variable groups; an unchanged save counts too); each run copies it. Default 1 (existing rows) |
| `applied_config_version` | int | yes | The `config_version` of the last successful apply (a repeated run brings its own). `needsApply` = deployed and it differs from `config_version`. Set to 1 for applications deployed before the column existed |
| `containers_json` | string(32000) | no | Containers seen last (after a run or a refresh): service, name, image, state, health, status, ports (`hostIp`, `hostPort`, `containerPort`, `protocol`; missing in rows written before 2026-12-05 = none), networks, and since 2026-12-20 the inspect details `id`, `imageId`, `restartCount`, `exitCode`, `startedAt`, `finishedAt`, `mounts` (null fields left out; too long: the details are dropped first, then the last containers); default `[]` |
| `containers_at` | datetime | yes | When they were read |
| `secret_refs_json` | string(4000) | no | JSON list of the workspace secret names the compose file references (`${{ secrets.NAME }}`; names, not values); default `[]` |
| `variable_refs_json` | string(4000) | no | JSON list of the workspace variable names the compose file references (`${{ vars.NAME }}`); default `[]` |
| `template` | string(63) | yes | Built-in Docker template the application was created from (`docs/superpowers/specs/2026-12-04-docker-templates-design.md`); null = a pasted compose file. Template applications are edited through their inputs; `compose_ciphertext` holds the compose file rendered at the last save |
| `template_version` | int | yes | The template's version at the last save |
| `inputs_json` | string(8000) | no | JSON object input name → value of the non-secret inputs (defaults applied, empty optional inputs left out); default `{}` |
| `template_secrets_json` | string(4000) | no | JSON object secret input name → workspace secret name, for the secret inputs given as `${{ secrets.NAME }}` (names, never values); default `{}` |
| `template_values_ciphertext` | string(40000) | yes | The other secret inputs (typed or generated): JSON object input name → value through `ISecretProtector` (purpose `docker-template-values`); revealed only by the audited reveal endpoint and decrypted by runs for the env file. Null = none |
| `memory_limit_mib` | int | yes | Template applications: memory limit of each container in MiB (6 to 1,048,576), written into the rendered compose as `deploy.resources.limits.memory`. Null = no limit (always null for compose applications) |
| `cpu_limit_millicores` | int | yes | Template applications: CPU limit in thousandths of a core (10 to 256,000, multiple of 10), written as `deploy.resources.limits.cpus`. Null = no limit |
| `memory_reservation_mib` | int | yes | Template applications: soft memory limit in MiB (6 to 1,048,576, not above `memory_limit_mib`), written as `deploy.resources.reservations.memory`. Null = none |
| `memory_swap_mib` | int | yes | Template applications: swap on top of the memory limit in MiB (0 = none, -1 = unlimited); written as `memswap_limit` = memory + swap (or -1). Null = Docker's default |
| `cpu_shares` | int | yes | Template applications: relative CPU weight (2 to 262,144), written as `cpu_shares`. Null = Docker's default (1024) |
| `cpuset` | string(100) | yes | Template applications: cores to run on (`0-3,5`), written as `cpuset`. Null = any core |
| `role` | string(20) | no | `app` (default), `proxy`: the host's Traefik system app (template `timeops-proxy`), at most one per host (filtered unique index). A proxy app has no domains and cannot be deleted while the host has domains (409 `DOCKER_PROXY_IN_USE`); or `instance`: TimeOps itself (name `timeops`, the compose project install.sh starts), created deployed by Settings → Instance domain, never run, hidden from the list (spec `2026-12-07-instance-domain-design.md`) |
| audit columns | | | |

### `docker_application_domains`

A domain the host's proxy routes to a service of a Docker application (C# `DockerAppDomain`, child of `DockerApp`;
spec `docs/superpowers/specs/2026-12-05-docker-domains-design.md`). Saving one never runs the application: the route
sync worker writes the proxy's files. Clusters will get their own table (`application_domains`).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `docker_app_id` | uuid | no | Composite FK `(workspace_id, docker_app_id)` → `docker_applications`, cascade |
| `docker_host_id` | uuid | no | The application's host (plain column, never changes): uniqueness per proxy |
| `hostname` | string(253) | no | Lowercase, IDN as punycode, no scheme / port / wildcard / IP (`Hostname.TryParse`) |
| `path` | string(200) | no | `/` or a prefix like `/api` |
| `strip_path` | bool | no | Remove the prefix before forwarding |
| `service` | string(63) | no | Compose service the proxy forwards to (its running containers) |
| `port` | int | no | Container port (template connection port, else the first port seen, else 80) |
| `https` | bool | no | Let's Encrypt HTTP-01 certificate and HTTP → HTTPS redirect; false for generated sslip.io names |
| `hsts` | bool | no | `Strict-Transport-Security` on the HTTPS router (one year, no subdomains, no preload); always false when `https` is false |
| `redirect_to_id` | uuid | yes | Plain column: another domain of the same application (no chains; the service refuses deleting a target) |
| `generated` | bool | no | An sslip.io name made by "Generate test domain" |
| `dns_status` | string(20) | no | `not_checked`, `ok`, `mismatch`, `missing`, `proxied` (Cloudflare range), `skipped` (sslip.io) |
| `dns_addresses` | string(500) | yes | JSON list of the addresses public DNS answered |
| `dns_checked_at` | datetime | yes | |
| `route_status` | string(20) | no | `pending`, `active`, `failed`, `waiting_proxy`, `inactive` (application not deployed) |
| `route_error` | string(1000) | yes | Why the last sync failed or the domain waits |
| `route_synced_at` | datetime | yes | |
| `cert_status` | string(20) | no | `none` (HTTP only), `not_checked`, `pending`, `issued`, `staging`, `failed`: what the proxy serves, from a TLS probe (spec `2026-12-06-certificates-design`). A probe that cannot reach the host keeps the last status and only sets `cert_error` |
| `cert_issuer` | string(200) | yes | Issuer of the served certificate (public data) |
| `cert_not_after`, `cert_checked_at` | datetime | yes | Expiry of the served certificate; last probe |
| `cert_error` | string(1000) | yes | Handshake error, the proxy's ACME error once a pending certificate failed, or why the probe could not run |
| `cert_pending_since` | datetime | yes | First probe that saw the certificate pending; `failed` after the issue timeout (`Domains:CertificateIssueTimeoutMinutes`) |
| `cert_renew_by` | datetime | yes | Issued / staging only: the proxy should have renewed the served certificate before this (expiry − min(30 days, a third of its lifetime) + `Domains:CertificateRenewalGraceDays`); past it with the same certificate = renewal overdue. Set by each probe; null otherwise (rows from before the column get it at their next probe, at most a day later). The Domains page filter `renewalOverdue` reads it within one workspace (no index of its own: the workspace's domains are few) |
| `change_token` | uuid | no | Concurrency token, new on every user change: a sync never overwrites a newer pending state |
| audit columns | | | |

### `settings`

Settings sections saved in the database (C# `Setting`; spec `docs/superpowers/specs/2026-12-08-settings-table-design.md`).
One row per section and scope: `workspace_id` null = installation-wide (`two_factor`: who must use two-factor authentication;
health checks, monitoring… later), set = a workspace's (`navigation`). `value` is the JSON of the section's record; fields it lacks take the section's defaults, so
a new field needs no migration. A section without a row uses appsettings, else its defaults. Never holds a secret (a
section stores a `credential_id`).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | yes | FK → `workspaces`, cascade; null = installation-wide |
| `key` | string(100) | no | The section (`SettingSections` catalog: `navigation`, `two_factor`); stored, never renamed |
| `value` | string(16000) | no | JSON (camelCase fields, enums as snake-case strings) |
| `change_token` | uuid | no | Concurrency token, new on every save; a save sending an older token gets 409 `CONCURRENCY_CONFLICT` |
| audit columns | | | |

### `security_rules`

Rules for the requests to TimeOps itself, installation-wide (C# `SecurityRule`; spec
`docs/superpowers/specs/2026-12-17-security-rules-design.md`, added 2026-12-17). A table of its own, not a `settings` section:
many rows, each with an order, a switch and its own history. Read into memory at start, after a save and every 30 seconds;
never during a request. A row with `system_key` is a rule TimeOps brings (`SystemSecurityRules`), added by the start.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `name` | string(100) | no | Shown in the list and written to the log |
| `normalized_name` | string(100) | no | Upper case; unique |
| `system_key` | string(50) | yes | `sign_in`; null = a rule someone created. Set: never deleted (service and repository refuse) |
| `kind` | string(20) | no | `rate_limit`, or `custom` (allow- and blocklists, SEC-42); never changes |
| `action` | string(20) | no | `block`, `log` |
| `position` | int | no | Order in the list; 0 = system rules |
| `enabled` | bool | no | |
| `conditions` | string(8000) | yes | JSON: groups ("or") of conditions ("and"), never queried by field. Null exactly for a system rule: its conditions are in the code |
| `permit_limit` | int | yes | Set, like `window_seconds`, exactly for `rate_limit`: 5–10,000 |
| `window_seconds` | int | yes | 10–3600 |
| `change_token` | uuid | no | Concurrency token, new on every save; an older token gets 409 `CONCURRENCY_CONFLICT` |
| audit columns | | | |

### `base_domains`

A domain whose wildcard DNS record (`*.apps.example.com`) the user created once, pointing at a proxy, so applications
get `<name>.apps.example.com` without a DNS change each time (C# `BaseDomain`; spec
`docs/superpowers/specs/2026-12-07-base-domains-design.md`). One table for every runtime: exactly one target is set
(check constraint `ck_base_domains_one_target`: `(docker_host_id IS NULL) <> (cluster_id IS NULL)`). Application
domains made from it are plain hostnames; nothing refers back to this row, so deleting it changes no route.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | No FK of its own: rows go with their target's composite FK (workspace delete cascades through `docker_hosts` / `clusters`) |
| `docker_host_id` | uuid | yes | Composite FK `(workspace_id, docker_host_id)` → `docker_hosts`, cascade |
| `cluster_id` | uuid | yes | Composite FK `(workspace_id, cluster_id)` → `clusters`, cascade; never set yet (cluster domains later) |
| `name` | string(189) | no | The suffix without `*.` (`Hostname.TryParse`; 253 − 63 − 1 leaves room for one label); not sslip.io |
| `is_default` | bool | no | Offered first in the Add domain dialog and used by "Generate domain"; the service keeps at most one per target (it moves the default; the first of a target is the default); no index enforces it, and the default lookup orders by name if two concurrent saves leave two |
| `dns_status` | string(20) | no | The wildcard check (a random label `timeops-check-xxxxxxxx.<name>` against the target's public addresses): `not_checked`, `ok`, `mismatch`, `missing`, `proxied` |
| `dns_addresses` | string(500) | yes | JSON list of the addresses the random label resolved to |
| `dns_checked_at` | datetime | yes | |
| audit columns | | | |

### `docker_application_runs`

One plan / apply / uninstall of a Docker application. Same lease/owner/interrupted rules as `application_runs`. No FK
to the application or the host: history survives their deletion (`app_name`, `compose_project` are snapshots). The run executes its
snapshot `compose_ciphertext` (the application's ciphertext copied as is) and `timeout_seconds`.

Other columns: `workspace_id` (FK, cascade), `app_id`, `docker_host_id` (lock scope), `app_name` (63), `compose_project` (63, the project the run acts on), `mode`
(`plan | apply | uninstall`), `status`, `triggered_by` (500), `owner_id` (200), `lease_expires_at`, `queued_at`,
`started_at`, `finished_at`, `revision` (written by a successful apply), `config_version` (the application's, or the
repeated run's; default 1 for older runs), `error_message` (4000), `steps_json` (32000:
Connect, Check Docker, Validate, Write compose file, Pull images, Start services / Stop services, Status),
`containers_json` (32000: the project's containers when the run ended), `changes_json` (32000, nullable: what `compose up --dry-run` reported, plan and apply: kind, name, service, action), `variable_group_ids_json` (1000: ordered attached groups, snapshot; `[]` = the default group), `secret_versions_json` (20000, nullable: secret name → `{ group, version }` the run resolved; values are never stored), `variable_values_json` (3000000, nullable: variable name → `{ group, value }` the run resolved; not secret), `template_values_ciphertext` (40000, nullable: the application's stored secret inputs, copied as is), `log_bytes`, `log_truncated`, `last_seq`,
audit columns.

### `docker_app_variable_groups`

A Docker application's attached variable groups in resolution order (the last group holding a name wins), like
`app_variable_groups` (`docs/superpowers/specs/2026-12-04-docker-secrets-design.md`). `id` (a new row per change; the
migration `AddDockerSecrets` backfilled the default group for existing applications, reusing the application id),
`workspace_id` + `docker_app_id` (composite FK → `docker_applications`, cascade), `workspace_id` + `group_id`
(composite FK → `variable_groups`, cascade for workspace deletion; the service refuses to delete a group a Docker
application attaches, and to add scopes to it: only groups without scopes for now), `position` (0-based).

### `docker_application_run_logs`

As `application_run_logs`: chunks of numbered lines (`seq_from`..`seq_to`) of one run, `step_id` naming the step in
`steps_json`; composite FK `(workspace_id, run_id)` → `docker_application_runs`, cascade.

### `build_runs`

One image build (spec `2026-12-12-builds-design.md`). Same lease/owner/interrupted rules as `application_runs`. No FK to
the repository or the Docker host: the Builds feature reaches them only through its ports, and history survives their
deletion (`repository_name`, `docker_host_name` are snapshots). A rebuild is a new row with `rebuild_of_id`.

Columns: `workspace_id` (FK, cascade), `source_kind` (`repository | path`), `build_method` (`dockerfile`),
`repository_id` + `revision` (255; repository builds), `repository_name` (200), `source_path` (1000; path builds, inside
`Builds:PathRoots`), `docker_host_id` (lock scope), `docker_host_name` (200), `dockerfile_path` (500, relative to the
context), `context_path` (500, relative to the source; `.` = root), `image_name` (255), `image_tag` (128, nullable: the
tag asked for), `built_tag` (128, nullable: the tag used; default the short commit SHA, or `latest` for a directory),
`no_cache`, `timeout_seconds` (60–14400), `rebuild_of_id`, `status`, `triggered_by` (500), `owner_id` (200),
`lease_expires_at`, `queued_at`, `started_at`, `finished_at`, `commit_sha` (64), `image_id` (100), `context_bytes`,
`error_message` (4000), `steps_json` (32000: Fetch source, Connect, Build image), `log_bytes`, `log_truncated`,
`last_seq`, audit columns.

### `build_run_logs`

As `application_run_logs`: chunks of numbered lines of one build; composite FK `(workspace_id, run_id)` → `build_runs`,
cascade.

### `pipelines`

A saved pipeline file (added 2026-12-20, spec `2026-12-20-pipelines-design.md`). Columns: `workspace_id` (FK, cascade), `name`
(100, the file's `metadata.name`), `yaml` (64000; the source of truth, hosts and repositories by name), `last_run_number`
(raised in the same save as the new run), audit columns.

### `pipeline_runs`

One execution of a pipeline. Same lease/owner/interrupted rules as `build_runs`. Composite FK `(workspace_id, pipeline_id)` →
`pipelines`, cascade: the history goes with its pipeline; the builds and
application runs it started stay. No FK to the host or the repositories.

Columns: `pipeline_name` (100, snapshot), `number`, `tag` (128), `yaml` (64000: the file this run executes), `docker_host_id` +
`docker_host_name` (255, snapshot), `commits_json` (64000: name, repository, branch and commit of each source; the commit is
null until the run resolved it), `deploy_of_run_id` (the run that built the version a "Deploy this version" run deploys;
no FK), `approved_environments_json` (32000: ids of the protected environments confirmed at the start; the worker applies
nothing in another one), both nullable (migration `AddPipelineDeploys`), `status`, `triggered_by` (500), `owner_id` (200), `lease_expires_at`, `queued_at`,
`started_at`, `finished_at`, `error_message` (4000), audit columns.

### `pipeline_run_steps`

The steps of a run, inserted with it. Composite FK `(workspace_id, run_id)` → `pipeline_runs`, cascade. Columns: `sequence`
(from 1), `name` (100), `type` (20: `build | deploy`), `status` (`pending | running | succeeded | failed | cancelled | interrupted |
skipped`), `message` (4000), `started_at`, `finished_at`, `children_json` (32000: kind, run id and label of the runs it started).
No log table: the log is that of the build (`build_run_logs`) or of the application run.

### `variable_groups`

Named sets of workspace secrets that applications attach in order (`docs/superpowers/specs/2026-11-12-secret-groups-design.md`).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)`. The **default** group's id is the workspace id (created with the workspace; migration `AddVariableGroups` backfilled one per workspace) |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `name` | string(63) | no | Lowercase letters, digits, `-`; unique `(workspace_id, name)` (also the list order); never renamed |
| `description` | string(500) | yes | |
| `provider` | string(20) | no | `timeops` (values in `workspace_secrets`); external stores later |
| audit columns | | | |

### `variable_group_scopes`

"Where it can be used": no row = anywhere. `id`, `workspace_id` + `group_id` (composite FK → `variable_groups`,
cascade), `workspace_id` + `cluster_id` (nullable = any cluster; composite FK → `clusters`, cascade in the database only so that
deleting a workspace works on Postgres; **the service refuses to delete a cluster a scope names**
(`CLUSTER_USED_BY_VARIABLE_GROUP`), so a restricted group never becomes unrestricted), `namespace_pattern`
(63: `*` matches any run, the whole name must match), `workspace_id` + `environment_id` (nullable = any environment,
and applications without one; composite FK → `environments`, cascade in the database only; **the environment delete
answers 409 `ENVIRONMENT_IN_USE`** while a scope names it). A scope matches when cluster, pattern and environment all
match.

### `environments`

Stages of a workspace (`docs/superpowers/specs/2026-11-13-environments-design.md`): `dev`, `staging`, `prod` or any
name. C# `AppEnvironment`. At most 50 per workspace.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` (target of rules and scopes) |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `name` | string(100) | no | As entered (trimmed); can be renamed |
| `normalized_name` | string(100) | no | Trimmed, lower case; unique `(workspace_id, normalized_name)` |
| `description` | string(500) | yes | |
| `color` | string(20) | no | A theme tone `muted` \| `info` \| `success` \| `warning` \| `danger`, or a picked `#rrggbb` (lower case) |
| `protected` | bool | no | Apply / uninstall of its applications need the name typed (`ENVIRONMENT_CONFIRMATION_REQUIRED`) |
| `sort_order` | int | no | Promotion path and list order (0 first) |
| audit columns | | | |

### `environment_rules`

Where an environment applies; replaced as a whole with the environment; at most 50 per environment. `id`,
`workspace_id` + `environment_id` (composite FK → `environments`, cascade), `target` (20: `cluster` for Kubernetes
applications, `docker_host` for Docker applications; default `cluster` for rows older than 2026-12-09; spec
`2026-12-09-docker-app-environments-design.md`), `workspace_id` + `cluster_id` (`cluster` rules: nullable = any
cluster; composite FK → `clusters`, cascade: a rule only guides placement), `workspace_id` + `docker_host_id`
(`docker_host` rules: nullable = any Docker host; composite FK → `docker_hosts`, cascade), `namespace_pattern` (63, same
syntax as scopes; always `*` for `docker_host` rules), `mode` (20: `default` pre-fills the application form, `only`
refuses other environments there). A rule never matches a place of the other target.

### `source_repositories`

Git repositories connected to a workspace (`docs/superpowers/specs/2026-11-12-source-repositories-design.md`). The
engine `TimeOps.Sources` fetches them; its cache lives on disk (`Sources:CacheDirectory`), never in the database.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` (target of later references from applications) |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `name` | string(63) | no | Lowercase letters, digits, `-`; unique `(workspace_id, name)` (also the list order); never renamed |
| `url` | string(500) | no | As entered (HTTPS; no credentials in it) |
| `normalized_url` | string(500) | no | Engine form (lowercase host, no `.git` / trailing `/`); unique `(workspace_id, normalized_url)` |
| `description` | string(500) | yes | |
| `credential_id` | uuid | yes | Composite FK `(workspace_id, credential_id)` → `credentials` (kind `token` or `username_password`), cascade for workspace deletion; the service refuses to delete a credential in use. Null = public repository |
| `auth_type`, `username`, `token_ciphertext` | | | **Legacy** (before the library; mapped as `Legacy*`): a token stored on the repository (purpose `source-token`). The startup move (`ICredentialMoveService`) turns each into a named `token` credential `<repo>-token` and clears them; dropped in a later migration |
| `last_tested_at`, `last_test_ok`, `last_test_message` (500), `last_test_sha` (64) | | yes | Last saved "Test connection"; cleared when the connection changes |
| audit columns | | | |

### `app_variable_groups`

An application's attached groups in resolution order (the last group holding a name wins). `id` (a new row per change:
links are replaced as a whole; the migration reused the application id for the backfilled default link),
`workspace_id` + `app_id` (composite FK → `applications`, cascade), `workspace_id` + `group_id` (composite FK →
`variable_groups`, cascade for workspace deletion; the service refuses to delete a group attached to an application),
`position` (0-based).

### `workspace_secrets`

Secrets applications reference as `${{ secrets.NAME }}` (`docs/superpowers/specs/2026-11-11-workspace-secrets-design.md`).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `group_id` | uuid | no | `(workspace_id, group_id)` FK → `variable_groups`, cascade for workspace deletion (the service refuses to delete a group holding secrets) |
| `name` | string(100) | no | Canonical UPPER_SNAKE_CASE; unique `(workspace_id, group_id, name)`; never renamed |
| `description` | string(500) | yes | |
| `value_ciphertext` | string(45000) | no | Value (≤ 32000 UTF-8 bytes, stored byte for byte) through `ISecretProtector` (purpose `workspace-secret`); never returned |
| `version` | int | no | 1, +1 on every new value; runs record the version they applied |
| audit columns | | | |

### `workspace_variables`

Non-secret configuration applications reference as `${{ vars.NAME }}`
(`docs/superpowers/specs/2026-12-20-workspace-variables-design.md`). It shares `variable_groups` with `workspace_secrets`; a
variable and a secret may have the same name.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `group_id` | uuid | no | `(workspace_id, group_id)` FK → `variable_groups`, cascade for workspace deletion (the service refuses to delete a group holding variables) |
| `name` | string(100) | no | Canonical UPPER_SNAKE_CASE; unique `(workspace_id, group_id, name)`; never renamed |
| `description` | string(500) | yes | |
| `value` | string(4000) | no | Plain text, 1 to 4000 UTF-8 bytes, stored as given |
| audit columns | | | |

### `apply_items`

Applications to re-apply after a secret's or a variable's value changed ("save and apply"): each runs its last successful apply
snapshot again with the new values. Items of one cluster start one after another (one active run per cluster).
`id`, `workspace_id` + `secret_id` (nullable, composite FK → `workspace_secrets`, cascade) or `variable_id` (nullable, composite
FK → `workspace_variables`, cascade; `ck_apply_items_one_source`: exactly one is set), `app_id`, `cluster_id`, `from_run_id`
(plain ids; the last successful apply when requested — the sequencer applies the application's last successful apply
at start time, so a newer apply is never rolled back), `order` (request order), `status` (`pending | started |
skipped`), `run_id`, `reason` (500), audit columns. Index `(status, cluster_id, order)`: the sequencer's clusters with
pending items and each cluster's next pending item (oldest request first, then `order`).

### `application_run_logs`

Log chunks of an application run, as `provision_run_logs`: `workspace_id`, `run_id` (composite FK → `application_runs`,
cascade), `step_id` (id of the step in `steps_json`, nullable), `seq_from`, `seq_to`, `content` (131072), `created_at`. Lines
never contain values or Secret data.

### Implemented now: single-server runs (2026-11-09)

The tables below describe the full design (clusters, playbooks across servers). What exists today is the
single-server subset; the rest is added with clusters:

- `provision_runs`: `id`, `workspace_id` (FK, cascade), `server_id` (**required** today, no FK), `server_name` (200) / `server_host` (255)
  snapshots, `profile` (100), `profile_hash` (32), `check_mode`, `inputs_json` (8000; sensitive values `****`),
  `step_count`, `status` (`queued | running | succeeded | failed | cancelled | interrupted`), `triggered_by` (500),
  `owner_id` (200), `lease_expires_at`, `queued_at`, `started_at`, `finished_at`, `count_ok/changed/failed/skipped`,
  `error_message` (4000), `log_bytes`, `log_truncated`, `last_seq`, audit columns. Not yet: `cluster_id`,
  `playbook`, `action`, `trigger`, `spec_snapshot_json`, `count_unreachable`.
- `provision_run_steps`: as below, but `run_server_id` (one server per run) and `profile` (one profile per run, on
  `provision_runs.profile`) are not created yet; composite FK `(workspace_id, run_id)` → `provision_runs`, cascade.
- `provision_run_logs`: as below without `run_server_id`; composite FK `(workspace_id, run_id)`, cascade.
- `provision_run_servers`: not created yet.
- Retention of runs: not implemented yet (see "Retention").

Indexes: the rows marked "now" in "Indexes" below; the others come with clusters.

### `provision_runs`

One execution of a playbook (one playbook run).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `cluster_id` | uuid | yes | Composite FK → `clusters`, cascade delete (history belongs to the cluster) |
| `server_id` | uuid | yes | For single-server runs; no FK (history survives server deletion). Today required (only single-server runs exist) |
| `server_name` | string(200) | no | Snapshot when queued (single-server runs; per-server snapshots later in `provision_run_servers`) |
| `server_host` | string(255) | no | Snapshot when queued |
| `playbook` | string(100) | no | e.g. `k3s-cluster`. Planned (with clusters) |
| `profile` | string(100) | no | Profile that ran, e.g. `k3s-server` (single-server runs) |
| `profile_hash` | string(32) | no | Hash of the profile content that ran |
| `action` | string(20) | no | `apply` \| `upgrade` \| `uninstall`. Planned |
| `check_mode` | bool | no | `true` = plan (dry-run): nothing is changed |
| `inputs_json` | string(8000) | no | Inputs of the run; sensitive values stored as `****` |
| `spec_snapshot_json` | string(64000) | no | Exactly what ran: playbook/profile versions and content hash, non-secret inputs, target servers and roles. Planned |
| `step_count` | int | no | Steps of the profile (progress) |
| `status` | string(20) | no | `queued` \| `running` \| `succeeded` \| `failed` \| `cancelled` \| `interrupted` |
| `trigger` | string(20) | no | `user` \| `retry`. Planned |
| `triggered_by` | string(500) | no | Actor |
| `owner_id` | string(200) | yes | Process/worker that runs it |
| `lease_expires_at` | datetime | yes | Extended by the owner; expired = interrupted (never re-run automatically) |
| `queued_at` | datetime | no | |
| `started_at` | datetime | yes | |
| `finished_at` | datetime | yes | |
| `count_ok` … `count_unreachable` | int | no | Recap totals over all servers (ok, changed, failed, skipped, unreachable); `count_unreachable` planned |
| `error_message` | string(4000) | yes | Masked |
| `log_bytes` | bigint | no | Stored log size |
| `log_truncated` | bool | no | Set when the per-run log cap (`Provisioning:MaxLogBytes`, default 20 MiB) is reached |
| `last_seq` | bigint | no | Last log line sequence stored in `provision_run_logs` (0 = none); live viewers continue after it |
| `profile_yaml` | string(64000) | no | The exact YAML the run executes (snapshot taken when queued); the worker never falls back to a profile by name. Migration `RequireRunProfileSnapshot` deleted the development runs queued before snapshots |
| `profile_id` | uuid | yes | Workspace profile it was started from; no FK (history survives deletion) |
| `source_template` | string(100) | yes | Template it was started from |
| `created_by`, `created_at`, `updated_by`, `updated_at` | | | Audit columns (`AuditedEntity`) |

### `provision_profiles`

A workspace's own profile (YAML), usually added from a template; managed by the user, never updated from the template.
YAML holds no secrets (a `default` on a sensitive input is rejected).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK; alternate key `(workspace_id, id)` |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade delete |
| `name` | string(100) | no | `metadata.name` of the YAML; unique per workspace |
| `description` | string(500) | no | `metadata.description` |
| `yaml` | string(64000) | no | Valid when saved (strict parser) |
| `content_hash` | string(32) | no | Hash of the YAML (as on runs) |
| `source_template` | string(100) | yes | Template it was added from |
| `created_by`, `created_at`, `updated_by`, `updated_at` | | | Audit columns |

### `provision_run_servers`

Per-server recap of a run (the recap line of one host).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | |
| `run_id` | uuid | no | Composite FK → `provision_runs`, cascade delete |
| `server_id` | uuid | no | No FK (history survives server deletion); unique with `run_id` |
| `server_name`, `server_host` | string | no | Snapshots taken when the run starts |
| `role` | string(10) | yes | `server` \| `agent` for cluster playbooks |
| `status` | string(20) | no | `pending` \| `running` \| `ok` \| `changed` \| `failed` \| `unreachable` \| `skipped` |
| `count_ok` … `count_skipped` | int | no | |
| `started_at`, `finished_at` | datetime | yes | |

### `provision_run_steps`

One step result on one server (one task result for one host). Inserted as `running` when the step starts,
updated when it ends.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | |
| `run_id` | uuid | no | For listing a run's steps in one query |
| `run_server_id` | uuid | no | FK → `provision_run_servers`, cascade delete |
| `sequence` | int | no | Order within the server |
| `profile` | string(100) | no | e.g. `k3s-server` |
| `step_key` | string(100) | no | Stable key from the profile YAML |
| `name` | string(200) | no | Display name |
| `status` | string(20) | no | `running` \| `ok` \| `changed` \| `failed` \| `skipped` |
| `message` | string(4000) | yes | Short result or error, masked, ≤ 4 KB. Full output is in the logs |
| `started_at` | datetime | no | |
| `finished_at` | datetime | yes | |
| `duration_ms` | int | yes | |

### `provision_run_logs`

Log output in chunks. Each chunk belongs to one step of one server (or to the run itself for system lines), so the
UI can filter by server or step.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | |
| `run_id` | uuid | no | Composite FK `(workspace_id, run_id)` → `provision_runs`, cascade delete |
| `run_server_id` | uuid | yes | Null for run-level lines. No FK: chunks are deleted with their run |
| `step_id` | uuid | yes | Null for run-level or server-level lines. No FK (same reason) |
| `seq_from`, `seq_to` | bigint | no | Line sequence numbers (per run, monotonic) covered by this chunk |
| `content` | string(131072) | no | The lines, secrets already masked |
| `created_at` | datetime | no | |

**Realtime and replay**: the reporter masks each line, assigns its `seq`, broadcasts it to SignalR group
`run:{id}` immediately, and flushes a chunk every ~1 s, 64 KB or at step end. A viewer loads stored chunks
(`GET .../runs/{id}/logs?afterSeq=n`), then joins the hub with its last `seq`; the hub first sends the unflushed
buffer above that `seq`, then live lines. The client drops duplicate `seq`s, so no line is lost on reconnect or when
opening a run halfway.

### `audit_events`

Append-only audit trail for every feature (`IAuditService.RecordAsync`), added 2026-11-11. **No foreign keys**: the
history outlives deleted workspaces, clusters and users. Not an aggregate root (own time and actor, never updated).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK, v7 (time-ordered; cursor tiebreak) |
| `workspace_id` | uuid | yes | Null for installation-level events (login, users) |
| `occurred_at` | datetime | no | UTC |
| `category` | string(20) | no | `cluster_resource` \| `workspace_secret` \| `cluster` \| `server` \| `application` \| `auth` \| `source_repository` \| `credential` \| `environment` \| `docker` \| `pipeline` |
| `action` | string(100) | no | `AuditActions` constants: `security_rule.create` / `.update` / `.delete`, `secret.reveal`, `secret.update`, `resource.update`, `resource.delete`, `workload.restart`, `workload.scale`, `pod.exec`, `docker.exec`, `server.file.upload`, `server.file.download`, `server.file.rename`, `server.file.delete`, `server.directory.create`, `variable_group.create`, `variable_group.update`, `variable_group.delete`, `source_repository.create` / `.update` / `.delete`, `credential.create` / `.update` / `.delete` / `.use`, `server.create` / `.update` / `.delete`, `environment.create` / `.update` / `.delete` / `.reorder`, `pipeline.create` / `.update` / `.delete`, `user.password_reset`, `user.create`, `user.password_change`, `user.two_factor_enable` / `.two_factor_disable` / `.two_factor_reset`, `user.recovery_codes_create`, `user.recovery_code_use`, `user.roles_update`, `user.lock`, `user.unlock`, `user.delete`, `role.permissions_update`, `role.create` / `.delete`, `token.create`, `token.revoke`, `token.revoke_all` |
| `outcome` | string(20) | no | `succeeded` \| `failed` \| `denied` (today only `succeeded` is written; `denied` comes with permissions) |
| `actor_user_id` | uuid | yes | Null when no user (workers) |
| `actor_name` | string(256) | no | The user's name at that time (`System` without a user) |
| `cluster_id` | uuid | yes | Cluster of a Kubernetes object |
| `target_type` | string(50) | no | `Secret`, `Deployment`, … |
| `target_key` | string(600) | no | Stable key for an object's history: `Kind/namespace/name` (a recreated object keeps its history), entity id for TimeOps objects |
| `target_name` | string(600) | no | Display name (`default/db`) |
| `details` | string(4000) | yes | Small JSON naming things (keys, replicas, uid). **Never secret values** |
| `trace_id` | string(32) | yes | W3C trace id of the request (matches the logs) |

Reads (`GET .../audit-events`, `docs/api/audit.md`, built 2026-11-13): newest first only, keyset cursor
`(occurred_at, id)` (no offset, no total), always a time range (default 7 days, at most 90); filters by category,
cluster and a case-sensitive contains search (actor, action, target name) inside the range. Actor, outcome and
object-history filters have their indexes and come later. Lists, polling and views are not audited, only writes and Secret reveals.

### `data_protection_keys`

Installation-level key ring of ASP.NET Data Protection (`PersistKeysToDbContext`), renamed to snake_case:
`id` (int identity PK), `friendly_name` (string(200), nullable), `xml` (string(16000), nullable; length
configured on the framework entity). Each key's secret in `xml` is an `encryptedSecret` element holding TimeOps'
`encryptedKey` (Base64 of version, master key id, nonce, tag, ciphertext). See the **Key ring** decision.

### `app_health`

The last health check of each application, any kind (spec `docs/superpowers/specs/2026-12-05-app-health-monitoring-design.md`):
one row per (workspace, kind, app), written by every check through `IAppHealthService`: cluster applications by the background worker (5 minutes), the
application page, Refresh and MCP; Docker applications by their worker (5 minutes, Refresh), Refresh and every run.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `kind` | string(20) | no | `cluster_application` \| `docker_application` |
| `app_id` | uuid | no | Plain column (no FK, like `last_run_id`): the id in `applications` or `docker_applications`. Deleting an application removes its row in the service; the worker prunes rows of applications no longer deployed |
| `state` | string(20) | no | `healthy` \| `progressing` \| `suspended` \| `degraded` \| `missing` \| `not_deployed` \| `stopped` \| `unknown` |
| `reason` | string(20) | no | `ok` \| `progressing` \| `suspended` \| `pod_failing` \| `object_failing` \| `object_missing` \| `not_deployed` \| `cluster_unreachable` \| `forbidden` \| `check_failed` \| `container_failing` \| `containers_stopped` \| `host_unreachable` |
| `message` | string(1000) | yes | One line for people, control characters removed, cut by `AppHealthReport.Create`; never a secret value |
| `metadata_json` | string(4000) | yes | `{ clusterId, namespace, objects, dockerHostId }`: names only, at most 10 objects of 300 characters, cut to fit |
| `checked_at` | datetime | no | The last check |
| `changed_at` | datetime | no | When `state` last changed |
| `consecutive_failures` | int | no | Checks in a row that were degraded, missing, stopped or unknown; 0 after a fine one |

Audit columns (`created_by`, `created_at`, `updated_by`, `updated_at`).

### `outbox_messages`

"Reconcile this aggregate" messages, saved in the same transaction as the change that needs them; claimed by the
outbox worker with a lease (`docs/outbox.md`). Installation-wide worker queries (no workspace filter), like run claims.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `type` | string(100) | no | `OutboxMessageTypes`: `docker.route_sync` (aggregate = Docker host). One handler per type |
| `aggregate_id` | uuid | no | Plain column (no FK): the row the type names. The handler reads its current state |
| `status` | string(20) | no | `pending` \| `processing` \| `processed` \| `failed` |
| `occurred_at` | datetime | no | When the change happened; oldest groups run first |
| `next_attempt_at` | datetime | no | Not claimed before this (backoff, "retry later") |
| `attempts` | int | no | Claims so far (a "retry later" is not counted); `failed` at the handler's `MaxAttempts` |
| `locked_by` | string(300) | yes | Claim token (worker + claim id); renew / complete / release only by it |
| `locked_until` | datetime | yes | The lease, renewed every third of `Outbox:LeaseSeconds` while the handler runs; expired → back to `pending` |
| `processed_at` | datetime | yes | Set on success; processed rows are deleted after `Outbox:RetentionHours` |
| `error` | string(2000) | yes | Last failure or "retry later" reason; never a secret |

Audit columns (`created_by`, `created_at`, `updated_by`, `updated_at`).

### `api_tokens`

Personal access tokens (`ApiToken`, added 2026-11-26; design `docs/superpowers/specs/2026-11-26-api-tokens-design.md`).
Installation-level: owned by a user, no `workspace_id`. Only the SHA-256 of a token is stored; the token is shown once.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK, v7 |
| `user_id` | uuid | no | FK → `users` (`fk_api_tokens_users_user_id`), cascade: deleting a user deletes its tokens |
| `name` | string(100) | no | Trimmed; unique per user among **active** tokens (service check, exact match) |
| `token_hash` | string(64) | no | SHA-256, lowercase hex |
| `display_prefix` | string(12) | no | First 12 characters (`tops_AbCdEfG`), for display |
| `scopes` | string(200) | no | Space-separated `ApiTokenScopes`: `mcp:read`, `mcp:logs` |
| `all_workspaces` | bool | no | True: every workspace the user can access; false: `api_token_workspaces` |
| `expires_at` | datetime | no | UTC; 7, 30, 90 (default), 180 or 365 days after creation |
| `last_used_at` | datetime | yes | Written at most once per minute |
| `revoked_at` | datetime | yes | Set once (user, system admin, or password reset) |
| `created_at`, `created_by`, `updated_at`, `updated_by` | | | `AuditedEntity` columns |

| Index | Serves |
|---|---|
| `token_hash` unique | Authentication: one lookup per MCP request (`FindByHashAsync`) |
| `(user_id, name)` | FK; the user's list (`ListForUserAsync`), active count (limit 50), name check |

The system admin list (`ListAllAsync`, newest first) scans the table: one row per token, few rows.

### `api_token_workspaces`

The workspaces a token selected (`ApiTokenWorkspace`, child of `api_tokens`, loaded with it). Empty when
`all_workspaces`.

| Column | Type | Null | Notes |
|---|---|---|---|
| `token_id` | uuid | no | PK part; FK → `api_tokens`, cascade |
| `workspace_id` | uuid | no | PK part; FK → `workspaces`, cascade: deleting a workspace removes the link only, the token never becomes "all" |

| Index | Serves |
|---|---|
| PK `(token_id, workspace_id)` | Loading a token's workspaces |
| `workspace_id` | FK (Postgres creates none): the workspace delete cascade |

### `users`

ASP.NET Core Identity users (`User : IdentityUser<Guid>`), installation-level, accessed through `UserManager`, plus `IUserRepository`
for what it lacks (lists, the lock, delete).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK, `Guid.CreateVersion7()` |
| `user_name`, `email` | string(256) | yes* | Both hold the email (trimmed); *always set by TimeOps |
| `normalized_user_name`, `normalized_email` | string(256) | yes* | Upper-case lookups (case-insensitive login) |
| `email_confirmed` | bool | no | Unused (no email flow) |
| `password_hash` | string(512) | yes | Identity v3 hash |
| `security_stamp` | string(64) | yes | Changes when the password changes; roles are read from the database, not from the cookie; cookies are revalidated against it every 5 minutes |
| `concurrency_stamp` | string(64) | yes | Identity's optimistic concurrency token |
| `phone_number` | string(32) | yes | Unused |
| `phone_number_confirmed` | bool | no | Unused |
| `two_factor_enabled` | bool | no | Sign-in asks for a code; the key is in `user_two_factor` |
| `lockout_end` | datetimeoffset | yes | Locked out until (5 failures → 5 minutes) |
| `lockout_enabled` | bool | no | True for every user |
| `access_failed_count` | int | no | Reset on successful login |
| `locked_at` | datetime | yes | Locked by a system admin since then; null = may sign in. Read by primary key on every signed-in request; not `lockout_end` |
| `created_at` | datetime | no | |

### `user_two_factor`, `user_recovery_codes`

Two-factor authentication of a user (added 2026-12-17; design `docs/superpowers/specs/2026-12-17-two-factor-design.md`),
accessed through `ITwoFactorRepository`. Installation-level; both go with the user (cascade) and are removed when two-factor is turned off.

| Column of `user_two_factor` | Type | Null | Notes |
|---|---|---|---|
| `user_id` | uuid | no | PK, FK → `users` (`fk_user_two_factor_users_user_id`), cascade |
| `key_ciphertext` | string(512) | yes | Confirmed key of the authenticator app (`ISecretProtector`, purpose `two-factor-key`, scope = the user id) |
| `last_used_step` | bigint | yes | 30-second step of the last accepted code; moved forward by one conditional `UPDATE`, so a code works once |
| `enabled_at` | datetime | yes | |
| `pending_key_ciphertext`, `pending_expires_at` | string(512), datetime | yes | A setup waiting for its first code (10 minutes) |

| Column of `user_recovery_codes` | Type | Null | Notes |
|---|---|---|---|
| `user_id` | uuid | no | PK with `code_hash`, FK → `users` (`fk_user_recovery_codes_users_user_id`), cascade |
| `code_hash` | string(64) | no | SHA-256 of the code, lowercase hex |
| `used_at` | datetime | yes | Null = unused; set by one conditional `UPDATE` |

Every query uses the primary keys; no other index.

### `roles`, `user_roles`

`roles` (`id`, `name` string(64), `normalized_name` string(64) unique, `concurrency_stamp` string(64)) holds the
system roles (`Roles.System`, never deleted): `system admin`, seeded on startup and granted through `user_roles`, and `admin` / `user` (`WorkspaceRoles`), inserted
by a migration with fixed ids and held only through `workspace_members`; and the roles system admins add, held the same way. `user_roles` (PK `(user_id, role_id)`, FKs to both, cascade delete) gives a user many roles.
Identity's `user_claims`, `user_logins`, `user_tokens`, `role_claims` exist with bounded columns (256, token values
512) but are unused.

### `workspace_members`

A user's role in one workspace (`WorkspaceMember`, added 2026-12-15; design
`docs/superpowers/specs/2026-12-15-workspace-members-design.md`). System admins have no row: they are admins everywhere
(`IWorkspaceAccessService`).

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK, v7 |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `user_id` | uuid | no | FK → `users` (`fk_workspace_members_users_user_id`), cascade |
| `role_id` | uuid | no | FK → `roles` (`fk_workspace_members_roles_role_id`), restrict: a role in use cannot be deleted; `WorkspaceRoles.AdminId`, `UserId` or an added role, never `system admin` |
| `created_at`, `created_by`, `updated_at`, `updated_by` | | | `AuditedEntity` columns |

| Index | Serves |
|---|---|
| `(workspace_id, user_id)` unique | One role per user and workspace; the role lookup (`ListRolesAsync`); the workspace FK |
| `user_id` | FK; a user's workspaces |
| `role_id` | FK; the users of a role (`CountUsersAsync`, `ListMemberIdsAsync`) |

### `role_permissions`

What a role may do in every workspace where someone holds it (`RolePermission`, added 2026-12-15). The permissions
themselves are constants (`Permissions`, `feature.action`). `user` and added roles have rows; `admin` and `system admin` hold every
permission in code (`IWorkspaceAccessService.ListPermissionsAsync`). The migration inserts the first grants
(`apps.deploy`, `builds.run`) once; system admins change them afterwards. Checked on every call: `docs/api/permissions.md`.

| Column | Type | Null | Notes |
|---|---|---|---|
| `role_id` | uuid | no | PK part, FK → `roles`, cascade |
| `permission` | string(64) | no | PK part; a value the code no longer knows is ignored |

## Indexes

| Table | Index | Serves |
|---|---|---|
| `app_health` | unique `(workspace_id, kind, app_id)` | One row per application; find before an upsert, `GET …/app-health` by kind / ids; the workspace FK |
| `app_health` | `(workspace_id, kind, state)` | Applications in a state (degraded ones; later alerts) |
| `docker_applications` | (none: full scan) | `ListHealthTargetsAsync`: every Docker application with `deployed`, all workspaces, once per Docker health round |
| `applications` | (none: full scan) | `ListHealthTargetsAsync`: every application with its "deployed" flag, all workspaces, once per health round (5 minutes); a full scan of a small table, so no index (a partial one on `inventory_count > 0` would not serve the prune, which needs every application) |
| `workspaces` | unique `slug` | Lookup by slug; default-workspace seed |
| `users` | unique `normalized_user_name` | Login lookup (`FindByNameAsync`) |
| `users` | `normalized_email` (unique enforced by Identity `RequireUniqueEmail`) | Login by email (`FindByEmailAsync`); "any user exists" for setup |
| `roles` | unique `normalized_name` | Role lookup; seeding; one role per name, ignoring case; the Roles list |
| `user_roles` | `role_id` | FK index; users of a role |
| `workspace_members` | unique `(workspace_id, user_id)` | One role per user and workspace; role lookup (`ListRolesAsync`); the workspace FK |
| `workspace_members` | `user_id` | FK index; a user's workspaces |
| `workspace_members` | `role_id` | FK index; the users of a role |
| `role_permissions` | PK `(role_id, permission)` | A role's permissions (`IRolePermissionRepository`); the FK |
| `user_claims`, `user_logins`, `user_tokens`, `role_claims` | FK indexes (Identity) | Identity internals |
| `credentials` | unique `(workspace_id, name)` | Name uniqueness (NULL names never collide) |
| `credentials` | unique `(workspace_id)` **where** `source = 'generated'` (`ux_credentials_workspace_key`) | One TimeOps key per workspace; its lookup |
| `credentials` | unique `(workspace_id, id)` (alternate key) | Composite FK target from `servers` and `source_repositories` |
| `servers` | unique `(workspace_id, name)` | Name uniqueness; servers list in name order (default). Other sorts, status filter and search scan the workspace's rows (few per workspace) |
| `servers` | `(workspace_id, credential_id)` | "Used by N servers"; in-use check on credential delete |
| `servers` | unique `(workspace_id, id)` (alternate key) | Composite FK target from `server_metric_samples` and `cluster_nodes` |
| `server_metric_samples` | `(workspace_id, server_id, sampled_at)` | History of a server (detail charts); FK index |
| `server_metric_samples` | `(sampled_at)` | Retention delete |
| `clusters` | unique `(workspace_id, name)` (now) | Name uniqueness; clusters list by name |
| `clusters` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `cluster_nodes`, `applications` |
| `cluster_nodes` | unique `(workspace_id, server_id)` (now) | A server is in at most one cluster; "is this server a node?" (server delete 409, run locks); FK index |
| `cluster_nodes` | `(workspace_id, cluster_id)` (now) | Nodes of a cluster; FK index |
| `applications` | unique `(workspace_id, cluster_id, namespace, name)` (now) | Name uniqueness per cluster namespace; cluster filter of the list; "cluster has applications"; FK index |
| `applications` | `(workspace_id, name)` (now) | Applications page in name order (default), paged; search and other sorts scan the workspace's rows; so do the Charts page's repository suggestions (`ListHelmRepoUrlsAsync`) |
| `applications` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target (future children) |
| `application_runs` | `(workspace_id, queued_at)` (now) | Application runs page, newest first, paged; its filters scan the workspace's rows |
| `application_runs` | `(workspace_id, app_id, queued_at)` (now) | Run history of one application; "has an active run" (`HasActiveRunAsync`, delete / forget check) |
| `application_runs` | unique `(cluster_id)` **where** `status IN ('queued','running')` (now, `ux_application_runs_active_cluster`) | One active application run per cluster; `TryAddRunAsync` maps its violation to 409 `APP_CLUSTER_BUSY` |
| `application_runs` | `(status, lease_expires_at)` (now) | Worker: queued backlog, expired leases |
| `application_runs` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `application_run_logs` |
| `application_run_logs` | unique `(workspace_id, run_id, seq_from)` (now) | Ordered replay and `afterSeq` paging; FK index |
| `docker_hosts` | unique `(workspace_id, name)` (now) | Name uniqueness; hosts list in name order |
| `docker_hosts` | unique `(workspace_id, server_id)` (now) | One host per server; "is this server a Docker host?" (server delete 409, provisioning lock); FK index |
| `docker_hosts` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `docker_applications` |
| `docker_applications` | unique `(workspace_id, docker_host_id, name)` (now) | Name uniqueness per host; the applications of a host (`ListOnHostAsync`: who owns its containers, images and volumes); host filter of the list; "host has applications"; per-host counts; FK index |
| `docker_applications` | `(workspace_id, name)` (now) | Docker apps page in name order (default), paged |
| `docker_applications` | `(workspace_id, environment_id)` (now) | Docker apps filtered by environment; environment counts and violations (`ListPlacementsAsync`) |
| `docker_applications` | `(environment_id)` (now) | FK index of the single-column FK (environment delete sets it null) |
| `docker_applications` | unique `(docker_host_id)` where `role = 'proxy'` (`ux_docker_applications_proxy_host`, now) | One proxy per host; `FindProxyAsync` |
| `docker_application_domains` | unique `(docker_host_id, hostname, path)` (now) | A hostname + path is routed once per proxy; `FindDomainOwnerAsync`; host-wide lists of the route sync |
| `docker_application_domains` | `(workspace_id, hostname)` (now) | `ListHostnameUsersElsewhereAsync`: the same hostname on another host (warning) |
| `docker_application_domains` | `(workspace_id, docker_app_id)` (now) | FK index; domains of an application (auto-included) |
| `docker_application_domains` | `(route_status)` (now) | Route sync worker: hosts with pending domains (all workspaces) |
| `docker_application_runs` | `(workspace_id, queued_at)` (now) | Docker runs list, newest first |
| `base_domains` | unique `(workspace_id, docker_host_id, name)` (now) | A name once per Docker host (`NameExistsAsync`, the create race); the list by host; the default of a host; FK index |
| `base_domains` | unique `(workspace_id, cluster_id, name)` (now) | The same per cluster (later); FK index |
| `settings` | unique `(key)` where `workspace_id IS NULL` (`ux_settings_installation_key`, now) | One installation row per section (NULLs never collide in a plain unique index); `FindAsync(null, key)` |
| `settings` | unique `(workspace_id, key)` where `workspace_id IS NOT NULL` (`ux_settings_workspace_key`, now) | One row per workspace and section (the first-save race); `FindAsync(workspaceId, key)`; FK index |
| `security_rules` | unique `(normalized_name)` | "Name taken" (the save decides). Lists read the whole table (at most 50 rules of each kind and the system rules): no other index |
| `security_rules` | unique `(system_key)` where `system_key IS NOT NULL` | One row per system rule (two replicas starting at once); `SystemKeyExistsAsync` |
| `outbox_messages` | `(status, next_attempt_at)` (now) | Outbox worker: due pending groups, expired leases, processed cleanup (all workspaces) |
| `outbox_messages` | `(type, aggregate_id, status)` (now) | Claim of one group, its live-claim check, "already open" check of the route sync sweep |
| `outbox_messages` | `(locked_by)` (now) | Renew, complete, release by claim token |
| `outbox_messages` | `(workspace_id)` (now) | FK index (workspace delete) |
| `docker_application_runs` | `(workspace_id, app_id, queued_at)` (now) | Run history of one application; "has an active run" (delete check) |
| `docker_application_runs` | `(workspace_id, docker_host_id, queued_at)` (now) | Runs of one Docker host (`?dockerHostId=`: the run keeping a host busy) |
| `docker_application_runs` | unique `(docker_host_id)` **where** `status = 'running'` (now, `ux_docker_application_runs_active_host`; was queued or running until migration `DockerRunQueue`, 2026-12-14) | One running run per Docker host: queued runs wait for the claim (`TryClaimRunAsync`, which also refuses while an older run of the host is queued); a second concurrent claim violates it and is not claimed |
| `docker_application_runs` | `(status, lease_expires_at)` (now) | Worker: queued backlog, expired leases |
| `docker_application_runs` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `docker_application_run_logs` |
| `docker_application_run_logs` | unique `(workspace_id, run_id, seq_from)` (now) | Ordered replay and `afterSeq` paging; FK index |
| `build_runs` | `(workspace_id, queued_at)` (now) | Builds list, newest first |
| `build_runs` | `(workspace_id, repository_id, queued_at)` (now) | Builds of one repository (`?repositoryId=`) |
| `build_runs` | `(workspace_id, docker_host_id, queued_at)` (now) | Builds of one Docker host (`?dockerHostId=`); the build keeping a host busy |
| `build_runs` | unique `(docker_host_id)` **where** `status IN ('queued','running')` (now, `ux_build_runs_active_host`) | One active build per Docker host; `TryAddAsync` maps its violation to 409 `BUILD_HOST_BUSY` |
| `build_runs` | `(status, lease_expires_at)` (now) | Worker: queued backlog, expired leases |
| `build_runs` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `build_run_logs` |
| `build_run_logs` | unique `(workspace_id, run_id, seq_from)` (now) | Ordered replay and `afterSeq` paging; FK index |
| `pipelines` | unique `(workspace_id, name)` (now) | One pipeline per name; the list by name; FK index |
| `pipelines` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `pipeline_runs` |
| `pipeline_runs` | unique `(workspace_id, pipeline_id, number)` (now) | A number once per pipeline; run list newest first; the last run of each pipeline; FK index |
| `pipeline_runs` | unique `(pipeline_id)` **where** `status IN ('queued','running')` (now, `ux_pipeline_runs_active`) | One active run per pipeline; `TryAddAsync` maps its violation to 409 `PIPELINE_RUN_ACTIVE` |
| `pipeline_runs` | `(status, lease_expires_at)` (now) | Worker: queued backlog, expired leases |
| `pipeline_runs` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `pipeline_run_steps` |
| `pipeline_run_steps` | unique `(workspace_id, run_id, sequence)` (now) | Steps of a run in order; FK index |
| `docker_app_variable_groups` | unique `(workspace_id, docker_app_id, group_id)` (now) | A group once per Docker application; its links (loaded with it); FK index |
| `docker_app_variable_groups` | `(workspace_id, group_id)` (now) | Docker applications attaching a group (group delete and scope checks); FK index |
| `docker_applications` | (none: `secret_refs_json LIKE '%"NAME"%'`) | `ListUsingSecretAsync` (secret delete check): scans the workspace's Docker applications |
| `docker_applications` | (none: `variable_refs_json LIKE '%"NAME"%'`) | `ListUsingVariableAsync` (variable "used by" and delete check): as for secrets |
| `application_runs` | (served by `(workspace_id, app_id, queued_at)`) | `FindLastSuccessfulApplyAsync`: an application's runs, filtered to succeeded applies and ordered by `finished_at` in the scan (one application's history) |
| `applications` | (none: `secret_refs_json` or `rendered_secret_refs_json LIKE '%"NAME"%'`) | `ListUsingSecretAsync` (candidates for "used by" / delete check / save and apply, then resolved per application): scans the workspace's applications; tens to hundreds of rows |
| `applications` | (none: `variable_refs_json` or `rendered_variable_refs_json LIKE '%"NAME"%'`) | `ListUsingVariableAsync`: as for secrets |
| `workspace_secrets` | unique `(workspace_id, group_id, name)` (now) | Name uniqueness per group (409 `SECRET_NAME_TAKEN`); `FindByNameAsync`; `ListInGroupsAsync` (resolution: names in the attached groups), `ListByGroupsAsync`, `CountByGroupAsync`; group FK index |
| `workspace_secrets` | `(workspace_id, name)` (now) | Secrets list ordered by name across groups |
| `applications` | `(workspace_id, source_repository_id)` | Applications using a repository (`ListNamesUsingSourceRepositoryAsync`, delete check); FK index |
| `source_repositories` | unique `(workspace_id, name)` | Name uniqueness (409 `SOURCE_REPOSITORY_NAME_TAKEN`); list order; FK index |
| `source_repositories` | unique `(workspace_id, normalized_url)` | One connection per repository (409 `SOURCE_REPOSITORY_URL_TAKEN`) |
| `source_repositories` | unique `(workspace_id, id)` (alternate key) | Composite FK target for later references |
| `source_repositories` | `(workspace_id, credential_id)` | FK index; "used by" of a credential (`ListUsingCredentialAsync`) |
| `variable_groups` | unique `(workspace_id, name)` (now) | Name uniqueness (409 `VARIABLE_GROUP_NAME_TAKEN`); list order |
| `variable_groups` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `workspace_secrets`, `variable_group_scopes`, `app_variable_groups` |
| `variable_group_scopes` | `(workspace_id, group_id)` (now) | A group's scopes (loaded with it); FK index |
| `variable_group_scopes` | `(workspace_id, cluster_id)` (now) | Cluster delete check (`ListNamesScopedToClusterAsync`); FK index |
| `variable_group_scopes` | `(workspace_id, environment_id)` | Environment delete check (`ListNamesScopedToEnvironmentAsync`); FK index |
| `environments` | unique `(workspace_id, normalized_name)` | Name uniqueness (409 `ENVIRONMENT_NAME_TAKEN`) |
| `environments` | `(workspace_id, sort_order)` | The list, in promotion order |
| `environments` | unique `(workspace_id, id)` (alternate key) | Composite FK target from `environment_rules`, `variable_group_scopes` |
| `environment_rules` | `(workspace_id, environment_id)` | An environment's rules (loaded with it); FK index |
| `environment_rules` | `(workspace_id, cluster_id)` | FK index (cluster delete cascade) |
| `environment_rules` | `(workspace_id, docker_host_id)` | FK index (Docker host delete cascade) |
| `applications` | `(workspace_id, environment_id)` | Applications filtered by environment; environment counts |
| `applications` | `(environment_id)` | Single-column FK index (the `SET NULL` on environment delete) |
| `app_variable_groups` | unique `(workspace_id, app_id, group_id)` (now) | A group once per application; the application's links (loaded with it); FK index |
| `app_variable_groups` | `(workspace_id, group_id)` (now) | Applications attaching a group (`ListAttachingGroupAsync`: delete check, scope narrowing check, "attached to"); FK index |
| `workspace_secrets` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `apply_items` |
| `workspace_variables` | unique `(workspace_id, group_id, name)` (now) | As `workspace_secrets`: name uniqueness per group, lookup of names in attached groups, count per group; group FK index |
| `workspace_variables` | `(workspace_id, name)` (now) | Variables list ordered by name across groups |
| `workspace_variables` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from `apply_items` |
| `apply_items` | `(status, cluster_id, order)` (now) | Sequencer: clusters with pending items (`ListPendingApplyClusterIdsAsync`), each cluster's next pending item (`FindNextPendingApplyItemAsync`; its `created_at` tiebreak is sorted in the few pending rows of a cluster) |
| `apply_items` | `(workspace_id, secret_id)` (now) | FK index (cascade delete with the secret) |
| `apply_items` | `(workspace_id, variable_id)` (now) | FK index (cascade delete with the variable) |
| `audit_events` | `(workspace_id, occurred_at, id)` (now) | Workspace feed, newest first, keyset cursor; time range |
| `audit_events` | `(workspace_id, category, occurred_at)` (now) | Filter by category (action filtered in the scan) |
| `audit_events` | `(workspace_id, actor_user_id, occurred_at)` (now) | Filter by actor within the workspace |
| `audit_events` | `(workspace_id, cluster_id, occurred_at)` (now) | Filter by cluster |
| `audit_events` | `(workspace_id, target_type, target_key, occurred_at)` (now) | History of one object (detail sheet) |
| `audit_events` | `(workspace_id, occurred_at)` **where** `outcome <> 'succeeded'` (now, `ix_audit_events_failures`) | "Failed / denied only" (few rows) |
| `audit_events` | `(occurred_at)` (now) | Retention delete across workspaces; system-wide view |
| `provision_runs` | `(workspace_id, queued_at)` (now) | Runs page, newest first (default), paged; its filters (status, plan/apply, search on profile/server name) and other sorts scan the workspace's rows |
| `provision_profiles` | unique `(workspace_id, name)` | Name uniqueness; profile list ordered by name; FK index |
| `provision_profiles` | unique `(workspace_id, id)` (alternate key) | Composite FK target (future children) |
| `provision_runs` | `(workspace_id, cluster_id, queued_at)` (planned) | A cluster's run history |
| `provision_runs` | unique `(cluster_id)` **where** `status IN ('queued','running')` (planned) | One active run per cluster (partial index, SQLite and Postgres) |
| `provision_runs` | unique `(server_id)` **where** `status IN ('queued','running')` (now, `ux_provision_runs_active_server`) | One active run per server; `TryAddAsync` maps its violation to a conflict. Gets `cluster_id IS NULL AND` in the filter when cluster runs are added |
| `provision_runs` | `(status, lease_expires_at)` (now) | Worker: queued backlog, runs with expired leases |
| `provision_runs` | unique `(workspace_id, id)` (alternate key, now) | Composite FK target from run children |
| `provision_run_servers` | unique `(run_id, server_id)` (planned) | Recap of a run |
| `provision_run_steps` | `(workspace_id, run_id, sequence)` (now) | Step list of a run; FK index |
| `provision_run_steps` | `(run_server_id)` (planned) | FK index (cascade delete from `provision_run_servers`) |
| `provision_run_logs` | unique `(workspace_id, run_id, seq_from)` (now) | Ordered replay and `afterSeq` paging; FK index |
| `provision_run_logs` | `(workspace_id, run_id, step_id, seq_from)` (planned) | Log of one step (UI filter) |

## Retention

**Outbox messages:** `processed` rows are deleted after `Outbox:RetentionHours` (default 24) by the outbox worker;
`failed` rows are kept.

**Audit events (planned):** `Audit:RetentionDays` (validated at startup), deleted by a worker through the
`(occurred_at)` index.

**Planned (not implemented yet):** keep the last N runs per cluster and/or X days (setting, validated at startup);
deleting a run cascades to its servers, steps and logs. **Implemented:** log size per run is capped
(`Provisioning:MaxLogBytes`, default 20 MiB; then `log_truncated`).

## Open for later versions

- Server labels (selectors for playbooks across servers), jump hosts (`servers.jump_server_id`).
- Credential rotation audit; host key history.
- Master key rotation (`TimeOps.Api rotate-master-key`, phase 2 of the master key spec); master key from a KMS / Vault.
