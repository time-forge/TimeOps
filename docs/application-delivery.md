# Application delivery plan (gaps compared with GitOps tools)

What TimeOps applications still lack compared with common GitOps tools, in the order we intend to build it. Those
tools are the reference because they are what most users know; TimeOps does not copy them (no Git-first model yet, no
CRDs of its own).
Engine and run details: `docs/kubernetes.md`. Overall plan: `docs/roadmap.md`.

Scope of this plan: **manual sync first**. Automatic sync (deploy on change, self-heal) comes after, and reuses the
same building blocks (see "Later: automatic sync").

## What exists (2026-11-11)

TimeOps already behaves like a GitOps tool with manual sync and no Git source:

| Capability | TimeOps | Usual GitOps equivalent |
|---|---|---|
| Sources | Helm repository, OCI registry, plain YAML | Helm repo, OCI, Git (Helm, Kustomize, directory) |
| Render | `helm template` (no `helm install`, no release Secret) | same (the repository service runs `helm template`) |
| Preview | **Plan**: server-side apply dry run per object (`create` / `update` / `unchanged` / `prune` / `conflict`) | Diff, `OutOfSync` |
| Apply | Server-side apply, field manager `timeops` | `kubectl apply` (client-side by default; SSA optional) |
| Health | Waits per kind after apply (Deployment, StatefulSet, DaemonSet, CRD Established) | Continuous, per kind, scripted checks for custom kinds |
| Prune | After a healthy apply; never Namespaces or CRDs | Prune option |
| Hooks | Helm `pre-*` / `post-*` hooks; `test*` skipped | Helm hooks mapped to PreSync / PostSync, plus the tool's own hooks |
| History | Runs with a snapshot (source, version, values) | Sync history |
| Adoption | **Adopt existing objects** option | Takes over by label/annotation |
| Secrets | Workspace secrets `${{ secrets.NAME }}`, values kept unless "Overwrite secrets", checksum rollout | No secret store; SealedSecrets / External Secrets Operator |

Note on secrets: GitOps tools do not restart pods when a Secret changes (env values are read only when a container
starts). TimeOps writes `timeops.io/secrets-checksum` on the pod template of workloads that read a changed workspace
secret, so they roll out; elsewhere a chart checksum annotation or a reloader controller gives the same effect.

## Gaps

### Group 1: needed for daily use

| Gap | Usual GitOps tool | TimeOps today |
|---|---|---|
| **Live app status** | The app page always shows Sync (`Synced` / `OutOfSync`) and Health, refreshed continuously | Known only after **Plan**; health is checked only during an apply |
| **Resource tree** | Deployment → ReplicaSet → Pod, health per node, click for details and logs | The run lists objects; the app page has no live tree and no links to the cluster pages |
| **Full diff** | Desired vs live, line by line, side by side | Plan lists changed **field paths** (`spec.replicas`), not old → new values |
| **Rollback in the UI** | History → Rollback to a revision | The Api can run a past run's snapshot (`StartAppRunRequest.FromRunId`); no button; no values diff between revisions |
| **Private repositories / registries** | Credentials for Helm repos, OCI registries, Git | Not supported: private charts fail at Render |

### Group 2: needed for serious use

| Gap | Notes |
|---|---|
| **Git source** | Repository + path + branch/tag: chart in Git, YAML directory, Kustomize. This is what makes a tool "GitOps"; webhooks and polling come with it |
| **Ignore differences** | Skip fields owned by something else, e.g. `spec.replicas` under an HPA. Without it, Plan always reports `update` and Apply overwrites the HPA's replica count |
| **Selective sync** | Sync only some objects; disable prune for one sync; Replace / Force for immutable fields |
| **Sync waves and full hooks** | Ordering by a sync-wave annotation; `PreSync` / `PostSync` / `SyncFail` hooks and hook delete policies. TimeOps does not tell install from upgrade, so a `pre-install` hook (e.g. a database init Job) runs again on every apply |
| **Health for more kinds** | Ingress (address assigned), PVC (`Bound`), Job (complete), custom kinds (scripted checks). The **tree** has a per-kind table since 2026-11-13 (CloudNativePG `Cluster`) and lists what operators create for their custom objects (Pods, Services, PVCs, Secrets, ConfigMaps, Jobs owned by them); what an **apply waits for** still treats other kinds as healthy once applied |
| **More values sources** | Several values files, values files from a repository, single parameter overrides |
| **Uninstall that keeps objects** | Cascade vs orphan: remove the application, keep its objects in the cluster |

### Group 3: later

- **Projects and permissions**: which application may deploy to which cluster / namespace, who may
  sync. Comes with permissions per role.
- **Notifications**: Slack / email when a sync fails or health turns `Degraded`.
- **Application generators / app of apps**: one template generating applications for many clusters or environments (see
  "Environments and promotion": TimeOps links the copies of an application by name instead).
- **Images per application**: show the images running; an image updater (watches registries and writes new
  tags back to Git).
- **Sync retry** with backoff.

## Order (manual sync)

1. **Live status, resource tree, full diff.** Phase 1 (built 2026-11-12, spec
   `docs/superpowers/specs/2026-11-12-application-resource-tree-design.md`): live tree of the application's objects and
   their children with health per object (`GET .../resources`, computed on request), and `sourceChanged` (source or
   groups differ from the last apply, no render). Phase 2: Refresh (render + dry run, the same render path as a run) to
   detect drift, a masked full diff, and a status summary stored on `applications` for the list's badges and filters.
2. **Rollback in the UI**: "Run again" on a finished run (the Api exists), and a values / version diff between two
   runs.
3. **Credentials for private Helm repositories and OCI registries**, encrypted with `ISecretProtector` like other
   secrets, passed to `helm` without reaching logs or the command line. Uses the repository + credential model of item
   5 step 2 (one Repositories page for Git, Helm and OCI; credential templates by URL prefix).
4. **Small fixes with real impact**: ignore `spec.replicas` when an HPA targets the workload (then general ignore
   rules), and tell install from upgrade for Helm hooks.
5. **Git source**, manual sync first (webhooks / polling come with automatic sync):
   1. Engine `TimeOps.Sources` (**built 2026-11-12**, `docs/superpowers/specs/2026-11-12-sources-engine-design.md`):
      resolve revision → SHA, per-workspace cache, guarded snapshot, prune; HTTPS public or token (GitHub, GitLab,
      Bitbucket, Azure DevOps, Gitea, self-hosted).
   2. Connection (**built 2026-11-12**, `docs/superpowers/specs/2026-11-12-source-repositories-design.md`):
      `source_repositories` (URL + encrypted token), API, Repositories page, "Test connection" (resolves `HEAD`),
      hourly cache worker. Since 2026-11-13 the token lives in the **credential library** (`docs/api/credentials.md`):
      a repository picks a `token` or `username_password` credential. Still to do: credential templates by URL prefix
      (one token for `https://github.com/my-org/`), and limiting a credential to its hosts (today any user who can pick
      a credential can send it to any URL; every such send is audited as `credential.use`).
   3. Deploy from Git (**built 2026-11-13**, `docs/superpowers/specs/2026-11-13-deploy-from-git-design.md`): "Fetch
      source" run step, local chart path in the renderer, value files from the repository, Helm / YAML directory
      detection, application form; runs record the commit ("Run again" uses it); a repository in use cannot be deleted.
      Chart dependencies must be vendored in `charts/` (`helm dependency build` would need `helm repo add`).
   4. Then: SSH deploy keys (pinned host keys), GitHub App (installation tokens), private Helm / OCI credentials.
   5. Then: Kustomize, private Helm dependencies (`helm dependency build` with registered credentials), values from
      another repository (a `$ref`-style reference); whole-repository extraction if symlinks to sibling folders are needed.

## Later: automatic sync

With item 1 in place, automatic sync is a policy on top of the same status:

- **Auto-sync**: when the status turns `OutOfSync` because the source changed (Git commit, new values), run Apply.
- **Prune**: allow automatic prune or not.
- **Self-heal**: when the cluster drifts (manual edit), apply again.

GitOps tools usually poll every few minutes plus Git webhooks; TimeOps would use the same worker as item 1, with the run locks it
already has (one application run per cluster).

## App as code (CRD), decided 2026-11-12

Goal: an application can be defined in the TimeOps UI **or** as a manifest in the cluster (`kubectl apply`, a Git
repo applied by CI), whether TimeOps runs outside the cluster (remote) or inside it.

### Decisions

| Topic | Decision |
|---|---|
| CRD | `applications.timeops.io` (`apiVersion: timeops.io/v1alpha1`, `kind: Application`), installed **optionally** when a cluster is created (needs permission to create CRDs; imported kubeconfigs may lack it), and later from a cluster action. Without it the UI works as today |
| Controller | **None in the cluster.** TimeOps already reaches every cluster's API: it watches / polls `Application` objects remotely. The same code works when TimeOps runs inside the cluster |
| Where `Application` objects live | **Any namespace.** The UI and the CLI create them in `timeops` when no namespace is given. With `kubectl`, a manifest without `metadata.namespace` lands in the kubeconfig's current namespace (usually `default`); the user guide tells users to set it explicitly |
| Destination | `spec.namespace` (deploy target) in the **same cluster** as the `Application` object; no `spec.cluster`, so a manifest in cluster A can never deploy to cluster B |
| Source of truth | Fixed **origin** per application. UI-created: the DB, nothing is written to the cluster. Manifest-created: the `Application` object; TimeOps imports it into the DB, shows it read-only in the UI ("managed by a manifest in the cluster"), and writes status back to its `.status` (sync, health, last run). No two-way editing |
| Runs, history, audit | Always in the DB, for both origins |
| Ownership of deployed objects | Unchanged: label `timeops.io/app=<app id>` on every object, plus the run inventory. Chart and application names only name objects (the release name is the application name); they never identify ownership |
| Link manifest → application | The DB maps the `Application` object's `metadata.uid` to the app id. A deleted and recreated manifest (new uid) with the same namespace + name is re-attached to the same application when that application's origin is a manifest |
| Values in manifests | Stored as plain text in etcd (unlike UI values, which are encrypted). No password in plain text: use `${{ secrets.NAME }}` or a secret tool of the team's own (below); TimeOps warns when values look like a secret (`LeakScanner`) |
| Deleted `Application` object or CRD | TimeOps never deletes deployed objects because a manifest disappeared: the application shows "Manifest missing" with **Keep as a UI application** or **Uninstall**. No finalizer on `Application` objects (with a remote TimeOps that cannot reach the cluster, a finalizer would leave the object and the CRD stuck in Terminating) |

Manifest format (same format for `timeops app apply -f`, the UI's "View as YAML" and export / import):

```yaml
apiVersion: timeops.io/v1alpha1
kind: Application
metadata:
  name: podinfo
  namespace: timeops            # any namespace; set it explicitly with kubectl
spec:
  namespace: podinfo-test       # deploy target, in this cluster
  source:                       # exactly one of: helm, oci, yaml, git
    helm:
      repoUrl: https://stefanprodan.github.io/podinfo
      chart: podinfo
      version: 6.17.0           # pinned
  values: |
    replicaCount: 2
    auth:
      password: ${{ secrets.DB_PASSWORD }}
  options:
    adoptExisting: false
    overwriteSecrets: false
    healthTimeoutSeconds: 300
```

Other sources: `oci: { reference, version }`, `yaml: |` (manifests), `git: { repoUrl, revision, path, valueFiles }`
(each run records the resolved commit SHA). `syncPolicy.automated` is added with automatic sync.

### Secrets in Git sources and team-managed keys

`${{ secrets.NAME }}` works in every source, Git included: the repository holds only the placeholder. Teams that manage
their own keys are not forced to use it; TimeOps applies whatever the source contains:

| Approach | In the source | TimeOps |
|---|---|---|
| External Secrets Operator | `ExternalSecret` pointing at Vault / AWS Secrets Manager / Azure Key Vault | Applied like any object (ESO installed in the cluster) |
| Sealed Secrets | `SealedSecret` encrypted for the cluster's key | Applied like any object |
| Existing Secret | The chart references it (`existingSecret: db-cred`) | Not touched: not in the inventory |
| SOPS (helm-secrets, ksops) | Encrypted values / manifests | **Not supported**: needs decryption keys (age / KMS) at render; later |

The user guide warns not to render a Secret that ESO (or another tool) also manages: both would overwrite each other.

### Deferred: permissions (known risk, accepted for now)

Reading `Application` objects from every namespace means: **anyone who can create an `Application` in any namespace
can deploy to any namespace of that cluster**, with the permissions of the kubeconfig TimeOps uses. Accepted until
permissions are built. Options to choose from then:

- An allow-list of namespaces per cluster from which `Application` objects are read ("apps in any namespace" plus
  allowed namespaces).
- Outside `timeops`, an `Application` may deploy only into its own namespace (like a Helm release).
- Projects: allowed sources, destination namespaces and kinds per project.
- A least-privilege kubeconfig / ServiceAccount per team namespace instead of one cluster-wide credential.

### Other points to handle

- Removing the CRD deletes every `Application` object of that cluster. From TimeOps, the disable action warns and asks
  whether those applications become UI-origin or are uninstalled. Removed directly in the cluster: the user's
  responsibility; TimeOps only marks the applications "Manifest missing" (see Decisions) and deletes nothing.
- CRD schema upgrades (`v1alpha1` → `v1`) must be rolled out to every cluster when TimeOps upgrades.
- Without the CRD, `kubectl` answers `no matches for kind "Application" in version "timeops.io/v1alpha1"`; the user
  guide shows this error and how to enable the CRD.

## Variable groups, built 2026-11-12

Spec: `docs/superpowers/specs/2026-11-12-secret-groups-design.md`; API: `docs/api/secrets.md` "Variable groups".

- Secrets belong to groups (`dev`, `production`, `shared`); a name is unique per group. Applications attach groups in
  order and `${{ secrets.NAME }}` resolves from the last group holding it: one chart / manifest for every environment,
  like variable groups in CI/CD tools.
- Every workspace has a `default` group (id = workspace id); existing secrets and applications were moved to it.
- `provider` per group (`timeops` today): an Azure Key Vault group later fetches values from the vault at run time
  (secret names map `DB_PASSWORD` ↔ `DB-PASSWORD`, Key Vault allows no `_`), nothing stored in TimeOps.
- Scopes ("where it can be used": cluster + namespace pattern) are enforced on save and at run. This also settles the
  manifest question of "App as code" above: a manifest names its groups (`spec.variableGroups: [shared, production]`), and a
  manifest in a dev cluster cannot use a group scoped to production. Who may edit or attach a group stays with role
  permissions (later).

### Variables in the same groups, built 2026-12-20

Spec: `docs/superpowers/specs/2026-12-20-workspace-variables-design.md`; API: `docs/api/variables.md`.

- `${{ vars.NAME }}` holds configuration that is not secret. It resolves from the same groups with the same rule and scope
  checks, works in any string value (ConfigMap, `env[].value`, annotations), and is readable everywhere.
- Each run records the values it used, so "needs apply" compares values. Workloads reading one through a ConfigMap or
  Secret roll by `timeops.io/variables-checksum`; `timeops.io/secrets-checksum` is unchanged.
- Groups are "variable groups" everywhere: UI, tables (`variable_groups`, ...), code (`VariableGroup*`), API
  (`/variable-groups`, `variableGroupIds`, `VARIABLE_GROUP_*`), renamed 2026-12-20.

### References inside a chart, built 2026-11-12

`${{ secrets.NAME }}` also works in a chart's own `values.yaml` and templates (and, later, charts from Git). This is
the "inject at render" model of vault plugins for GitOps tools, without their weak point: those tools cache rendered
manifests and show them in diffs, while TimeOps never stores a render and masks values in logs and diffs.

- After `helm template`, the rendered manifests are scanned. References in a Secret's `stringData` or base64 `data`
  (`b64enc`) resolve from the application's groups, with the same scope checks. Anywhere else they fail the run: a
  literal placeholder must never reach a pod as a password.
- The application's own values are substituted before helm, with every `${{` kept as `$${{`. The second pass therefore
  resolves only what the chart wrote: escapes and secret values that contain `${{` stay text.
- Names only the render shows are unknown on save (a typo surfaces at Plan). A successful apply records every name the
  render held (`rendered_secret_refs_json`), so "in use", "save and apply" and "secrets changed" cover them. They are
  current as of that apply: a chart version that stops using a name releases it only after the next apply.
- Applications saved before secrets existed with a valid `${{ secrets.X }}` outside a Secret (refused on save since)
  now fail at run instead of deploying the text; `$${{` keeps it.

Vault outside TimeOps, two routes (both later):

- **Provider on the group** (`azure-keyvault`, ...): TimeOps reads the vault at run time and substitutes as today. No
  install in the cluster; values pass through TimeOps in memory.
- **External Secrets Operator in the cluster** (the route GitOps tools recommend): the chart holds an `ExternalSecret`, ESO
  creates and refreshes the Secret, and TimeOps never sees a value. It works today if ESO is installed; later TimeOps can
  install ESO as a managed application and document the `ExternalSecret` pattern.

## Environments and promotion (decided 2026-11-13, not built)

How one application runs in several stages (dev, staging, prod), after comparing GitOps tools (an application
generator + values per environment), release-management tools (release snapshot promoted across environments,
variables scoped by environment), promotion controllers (artifacts promoted through stages) and PaaS tools that model
environments as copies.

**Today, without environments**, one chart already serves several stages: create one application per stage with the
same source, its own cluster / namespace, its own variable groups (same secret names, other values) and its own values
(typed in the application, or a `values-prod.yaml` from the repository). Missing: a stage label, shared rules, and a
way to move a tested version forward.

### Decisions

- **The workspace is the project.** No project level; environments live in a workspace.
- **Environment**: named freely per workspace (`dev`, `prod`, `N8n dev env`), with an order (the promotion path), an
  optional description and colour, and `protected` (apply / uninstall need a confirmation, later an approval).
- **An application picks one environment** (not the cluster): one cluster can hold `dev-apps` and `prd-apps`. "One
  cluster per environment" is the special case, enforced with an **environment rule**: cluster + namespace pattern →
  environment, mode `default` (pre-fills the form) or `only` (refuses another environment). Same matching as secret
  group scopes.
- **Variable group scopes** gain an optional environment ("only for prod").
- **Deleting an environment** that applications use is the user's responsibility for now (FK cascade as everywhere;
  a refusal can come later).

### Level 1: environments (built 2026-11-13)

Spec `docs/superpowers/specs/2026-11-13-environments-design.md`, API `docs/api/environments.md`. As decided below,
plus: protected confirmation also on rollback and "apply again"; "save and apply" leaves protected applications
unchecked; the Environments page counts applications outside their rules.

| Table | Change |
|---|---|
| `environments` (new) | `id`, `workspace_id`, `name` (unique per workspace), `description`, `sort_order`, `protected`, `color` (theme token), audit columns. Indexes: unique `(workspace_id, name)`, `(workspace_id, sort_order)`, alternate key `(workspace_id, id)` |
| `applications` | `environment_id` nullable (existing applications: none) |
| `environment_rules` (new) | `workspace_id`, `environment_id`, `cluster_id`, `namespace_pattern`, `mode` (`default` \| `only`) |
| `variable_group_scopes` | `environment_id` nullable |

UI: **Applications → Environments** page (list, order, protected, rules); an environment column, filter and badge on
applications, runs and audit; the application form picks the environment (pre-filled by the rules). Audit
`environment.create` / `.update` / `.delete`.

### Level 2: promotion (later)

- **Copies of one application are linked by name**: `n8n` in dev and `n8n` in prod are the same application (names
  never change; one application of a name per environment). No new table.
- **Clone to environment** (once): copy an application into another environment, then change what belongs to the
  environment: cluster / namespace, variable groups, values.
- **Promote** (every release): copy the **version** (Git commit, chart version) of the last successful run in the
  previous environment to the next one, then plan / apply there. Variable groups and values of the target stay as they
  are: promote versions, never configuration (as GitOps promotion tools do).
- The version comes from `application_runs` (they already store the snapshot and commit); a `releases` table only if
  that is not enough.
- A view comparing the environments of an application (which version runs where). Audit `application.promote`.
- Shared base values are not planned: common values belong in the chart's `values.yaml`, each application keeps only
  what differs.
