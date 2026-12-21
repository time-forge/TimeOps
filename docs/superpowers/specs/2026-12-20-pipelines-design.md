# Pipelines (design, 2026-12-20)

Status: **approved 2026-12-20**. Phases 1 and 2 built 2026-12-20.

Phase 1 differs from the text below in three points: `pipeline_runs` also stores `docker_host_id` and `docker_host_name` (the
run page shows the host after a rename or a delete); `deploy_of_run_id` comes with phase 2; creating, changing and
deleting a pipeline is audited (category `pipeline`).

Phase 2 differs in four points: `pipeline_runs` also stores `approved_environments_json` (the worker applies nothing in a
protected environment that nobody confirmed at the start); starting and cancelling always need `builds.run`, also for a
file without a build step (the route declares one permission); such a file needs no sources and may have a fixed tag;
"Deploy this version" uses the earlier run's own file and host, not the pipeline's current file.

A **pipeline** is a saved way to turn code into running applications: fetch one or more repositories, build one or more
images under one tag, optionally put that tag in a variable and apply Docker applications. Today each of these is a
separate manual action (Builds, Variables, Docker apps).

## Decided with the user

- Name: **Pipeline** (the definition) and **pipeline run** (one execution). No "auto deploy" on an application: an
  application does not know how its image is made.
- The definition is a **YAML file**, `kind: Pipeline`, like profiles. A drag-and-drop editor over the same file comes later.
- Every step has a `type` and its own settings under `with`. First types: `build`, `deploy`.
- Several repositories in one pipeline (`sources`).
- An image reaches an application through the existing `${{ vars.NAME }}`. No `${{ release… }}` and no Release entity now.
- No registry now: images are built on the Docker host that runs the applications.
- Started by hand. **Triggers are a separate feature** that calls a pipeline ("Later: triggers" below).
- Live progress, as provisioning runs have.

## Approaches

| | Trade-off |
|---|---|
| **A. The pipeline starts the existing runs** (a build run, a Docker application run) and waits for them. **Picked** | Reuses their engines, locks, logs and pages; a pipeline run is only an ordered list of them |
| B. The pipeline builds and applies by itself | One log, but a second copy of the build and apply logic and of their host locks |
| C. A general workflow engine (`run`, `if`, jobs) | Most flexible; needs runners and isolation for arbitrary commands, and repeats what CI services already do |

## The file

```yaml
apiVersion: timeops/v1
kind: Pipeline
metadata:
  name: shop
spec:
  dockerHost: server-1
  tag: 1.4.${{ run.number }}
  sources:
    api: { repository: shop-api, branch: main }
    fe:  { repository: shop-fe }              # branch: default = the repository's default branch
  steps:
    - name: Build api
      type: build
      source: api
      with: { context: ., dockerfile: Dockerfile, image: shop/api }
    - name: Build fe
      type: build
      source: fe
      with: { image: shop/fe }
    - name: Deploy staging
      type: deploy
      with:
        variable: { group: staging, name: SHOP_TAG }
        apps: [api, fe]
```

- Strict parsing: an unknown key, type or a wrong `kind` is an error that names the line.
- `source` may be left out when there is exactly one source. `context` defaults to `.`, `dockerfile` to `Dockerfile`
  (relative to the context), as a build does today.
- `tag` defaults to `${{ run.number }}`. With a build step it **must contain** `${{ run.number }}`: a tag is never written
  twice, or going back to an older run would start another image. `run.number` is the only expression allowed.
- `deploy`: `variable` is optional. Without it the step only applies the applications again.
- Steps run one after the other, top to bottom; the first failure stops the run and the rest are `skipped`.
- Limits: 64 KB, 10 sources, 30 steps, 20 applications per step.
- Repository, host, group and applications are written by **name**. They are checked when the file is saved and again when
  a run starts, before anything is built: they exist, and the applications are on `dockerHost` and read the variable from
  that group. After a rename the next start is refused with the missing name.
- Not in the file: triggers, commands (`run`), conditions, parallel steps. `triggers` is refused as an unknown key.

## Data

Three new tables, every one with `workspace_id`; no existing table changes. SQLite and Postgres migrations.

| Table | Holds |
|---|---|
| `pipelines` | `name` (unique per workspace), `yaml`, `last_run_number`, created / updated at and by |
| `pipeline_runs` | `pipeline_id`, pipeline name, `number` (unique per pipeline), `tag`, **`yaml` snapshot**, `commits_json` (source → repository, branch, SHA), `deploy_of_run_id`, the usual run columns (status, owner, lease, times, triggered by, error) |
| `pipeline_run_steps` | `run_id`, `sequence`, `name`, `type`, `status`, times, `message`, `children_json` (kind `build` or `docker_app`, run id, label): a deploy step has one child per application |

Logs are not copied: each child run keeps its own. Deleting a pipeline deletes its runs; the builds and application runs
they started stay. A pipeline with an active run cannot be deleted.

## Running

1. `StartAsync(workspace, pipeline, request, triggeredBy)`: parse, check every name and the user's permissions, take the
   next number, insert the run as `queued`. **One active run per pipeline** (filtered unique index); a second start gets 409.
   The request can carry a commit per source; left out = the newest of the branch. Triggers will use this.
2. `PipelineRunWorker` (`LeasedRunWorker`) claims it. **All commits are resolved first** and stored, so every image comes
   from the commits fixed at the start.
3. `build` step: starts a build run through `IBuildService` with the SHA and the tag. While the host is busy with
   another build the step waits (at most 30 minutes), then fails.
4. `deploy` step: sets the variable (created when missing, audited as any change), then applies each application in order
   through `IDockerAppRunService`, waiting for each to end well before the next.
5. The worker reads the children's status from the database until they end.

**Failure.** A failed deploy does not undo what was already done: applications applied before it run the new version, and the
variable keeps the new tag, so the others show "needs apply". The run page says which applications changed.

**Cancel** also cancels the active child run.

**Restart of TimeOps.** The run becomes `interrupted`, like every other run (`.claude/rules/jobs.md`: interrupted work is
never resumed automatically, a step may have changed a server half-way). The user starts a new one.

**Going back.** "Deploy this version" on an earlier succeeded run starts a run with only the deploy steps and **that run's
tag**; nothing is built. A host keeps the newest 3 images per name (`Builds:ImagesToKeep`), so an older version may be
gone: the apply then fails naming the image.

## Permissions

New `pipelines.edit` (create, change, delete). Starting needs `builds.run` when there is a build step; a deploy step also
needs `apps.deploy`, `variables.edit` when it sets a variable, and for a protected environment `apps.deploy_protected` plus
its name typed in the start dialog. All are checked **when the run starts**, because the worker has no user.

## API and live updates

Under `/api/v1/workspaces/{ws}`: `/pipelines` (list, create), `/pipelines/{id}` (get, update, delete), `/pipelines/validate`,
`/pipelines/{id}/runs` (list, start), `/pipeline-runs/{id}` (get), `/pipeline-runs/{id}/cancel`, `/pipeline-runs/{id}/deploy`.
Hub `/hubs/pipelines`: run status and step changes. The log of a child comes from the hub its kind already has.

## Pages

Menu **Build → Pipelines**: list (name, last run, tag, status), an editor (the existing YAML editor, errors by line) and:

```
shop  #12   1.4.12   Running                        [Cancel]
api a1b2c3 · fe 9f8e7d · started by tai, 1m 20s
--------------------------------------------------------------
v Build api        0:41  |  #9 [build 4/6] RUN dotnet publish
> Build fe         0:39  |  #10 DONE 12.4s
  Deploy staging         |  #11 exporting to image
```

## Changes to existing code

Additions only; current behaviour stays:

1. `IDockerAppRunService.StartApprovedAsync`: start for work approved earlier, without a signed-in user. Cluster
   applications already have the same method.
2. `IBuildSources.ResolveAsync`: branch → commit without a checkout.
3. `Permissions`: `pipelines.edit`; the menu entry; worker, hub and service registration.

## Phases

1. File, tables, `build` steps, API, run page with live log.
2. `deploy` steps and "Deploy this version".

Each phase starts with failing tests (parser, references, permissions, claim, failure, cancel, interrupted) and runs the
suites on SQLite and Postgres. Docs in the same change: `docs/api/pipelines.md`, a user guide page, `docs/database.md`,
`.claude/rules/jobs.md`, `docs/roadmap.md`.

## Later

**Triggers** (separate feature, noted 2026-12-20). Table `triggers`: `pipeline_id`, `type` (`push`, later `schedule`),
`enabled`, `source` (a source name of the pipeline; repository and branch are read from there, never copied), `paths_json`,
`last_commit`, `next_check_at`.

- **Polling first**: a worker takes due triggers, asks Git for the branch's commit and compares it with `last_commit`; when
  it differs, the changed files (`git diff --name-only`) are matched against `paths` in C#. Works behind NAT and with every
  Git host. A webhook later only means "check now".
- The pipeline run and the new `last_commit` are saved in one transaction. Enabling a trigger only records the commit.
- Any match runs the whole pipeline. While a run is active, only the newest push waits.

Also later: registry push and cluster applications (they cannot use an image that is only in a host's Docker), images from
an outside CI, a Release entity, build arguments and secrets, parallel steps, the drag-and-drop editor.
