# Deploy from Git (design, 2026-11-13)

Step 3 of "Git source" (`docs/application-delivery.md`, Order item 5). Step 1 built the engine `TimeOps.Sources`
(`2026-11-12-sources-engine-design.md`), step 2 the connected repositories (`2026-11-12-source-repositories-design.md`).
This step lets an application take its chart or manifests from a connected repository: pick the repository, a path and
a revision; every run fetches, renders and records the exact commit. Manual only (no webhooks, polling, auto-sync).

## Scope

| In this step | Later |
|---|---|
| Source type **Git**: repository, path, revision, value files | Kustomize (`kustomization.yaml` fails with a clear message), plugins |
| Helm chart in the path (`Chart.yaml`) with its dependencies vendored in `charts/` | `helm dependency build` (needs `helm repo add`, i.e. writing the host's helm config) and private dependencies |
| Plain YAML directory (`*.yaml`, `*.yml` of the path, not recursive) | Recursive directories, include / exclude globs |
| Run step **Fetch source**, commit recorded on the run, "Run again" redeploys that commit | Detecting new commits without a run (status `OutOfSync` from Git), webhooks |
| Cache owner check: a work directory belongs to a queued or running application run | |
| Repository delete refused while applications use it | |

## Model

`applications` (and the run snapshot on `application_runs`) gain the Git source; the Helm fields stay null for it:

| Column | Notes |
|---|---|
| `source_repository_id` | `(workspace_id, source_repository_id)` → `source_repositories`; cascade in the database (workspace delete), the service refuses a repository delete while applications use it (`SOURCE_REPOSITORY_IN_USE`) |
| `source_path` (500) | relative path in the repository (`apps/n8n`); empty = repository root. Same rules as the engine's `SubPath` |
| `source_revision` (255) | branch, tag, `refs/...` or full SHA, as entered; default `HEAD` |
| `value_files_json` (4000) | ordered list (≤ 20) of value files relative to the path (`values-prod.yaml`); Helm only |

`application_runs` also gets `commit_sha` (64), `commit_ref` (255), `commit_subject` (200): what the run deployed. A run
started with **Run again** (`fromRunId`) copies the old run's snapshot with `source_revision` = its `commit_sha`, so it
redeploys exactly that commit.

## Run

Steps for a Git source: Connect → **Fetch source** → Render → Plan → Apply → Wait for health → Prune (uninstall does not
fetch).

**Fetch source** (Infra, before Render, after the secrets were resolved and the cluster connected):

1. Load the repository (missing → run fails "repository deleted"); decrypt its token; `SourceLocation.Parse(url,
   workspaceId)`.
2. `ResolveAsync(revision)` → SHA + ref. Log `Revision main → 1a2b3c4 (refs/heads/main)`.
3. `CheckoutAsync(..., new CheckoutOptions(path), new WorkOwner("app-run", runId))` → snapshot; log the commit (short
   SHA, author, subject) and file count. Record `commit_*` on the run.
4. Detect the kind in `RootPath`: `Chart.yaml` → Helm; `kustomization.yaml` / `.yml` / `Kustomization` → fail
   "Kustomize is not supported yet"; otherwise YAML files of the directory (none → fail "no chart or manifests").
5. The snapshot is disposed when the run ends (`finally`), whatever the outcome.

Engine errors become the step's error with the engine's (masked) message; the kind decides the wording
(`authentication_failed` → "the repository's token was refused; edit the repository").

**Render:**

- Helm: `RenderRequest` with `Source = LocalChart`, `Chart = RootPath`, value files resolved inside `RootPath`
  (outside or missing → fail before helm), then the application's own values (last wins, as today). If `Chart.yaml`
  declares `dependencies` and `charts/` is missing or empty, the run fails before helm: "vendor the dependencies
  (`helm dependency build`, commit `charts/`)". Decided while building: `helm dependency build` against an https Helm
  repository requires `helm repo add`, which would write the host's helm configuration.
- YAML directory: files in name order, joined with `---`, rendered like a Plain YAML source.
- Secret references: unchanged. Value files from the repository are part of the chart's input, so `${{ secrets.X }}`
  there resolves only inside Secrets (second pass), exactly like a chart's own `values.yaml`. The application's values
  keep the first pass.

## API and UI

- `CreateAppRequest` / `UpdateAppRequest`: `sourceType: "git"`, `sourceRepositoryId`, `sourcePath`, `sourceRevision`,
  `valueFiles`. Validation: repository exists in the workspace (`APP_SOURCE_REPOSITORY_UNKNOWN`), path / revision /
  value file syntax (engine rules), value files only for Git.
- `AppResponse`: the four fields + `sourceRepositoryName`. `AppRunResponse`: `commitSha`, `commitRef`, `commitSubject`.
- Form: source **Git repository** → repository select (connected repositories, link "Connect one" when none), Path,
  Revision (placeholder `HEAD`), Value files (one per line). Application page shows repository, path, revision; run page
  shows the commit (short SHA linkable when the URL is GitHub / GitLab / Bitbucket, subject, ref).

## Cache owner

`SourceCacheWorker` answers `isOwnerActive` from the run table: kind `app-run` → the run is queued or running
(`IAppRepository.IsRunActiveAsync(runId)`, a worker-side method without workspace id, listed in the backend rule's
exceptions). Unknown kinds → inactive.

## Not changed

Helm repository, OCI and Plain YAML sources; `sourceChanged` on the application page compares the stored source (a new
commit on the branch is not detected until the next run: that is auto-sync's job, later).

## Docs

`docs/database.md`, `docs/api/applications.md`, `docs/kubernetes.md`, user guide (`applications/git.md`, the n8n
walkthrough's step 5 becomes real), `docs/application-delivery.md` step 3 built.

## Left to the builder

Exact log wording, component split, the commit link format per host.
