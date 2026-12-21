# Pipelines API

A pipeline is a saved YAML file that builds images from connected repositories, all under one tag, and deploys them to
Docker applications. A **pipeline run** executes it: it fixes the commit of every source, then starts ordinary builds
(`docs/api/builds.md`) and application runs (`docs/api/docker.md`) one after the other on the file's Docker host. Design:
`docs/superpowers/specs/2026-12-20-pipelines-design.md`. Every route needs a session; enums are snake_case strings.

## The file

```yaml
apiVersion: timeops/v1
kind: Pipeline
metadata:
  name: shop                      # unique in the workspace, at most 100 characters
spec:
  dockerHost: server-1            # name of a Docker host of the workspace
  tag: 1.4.${{ run.number }}      # default ${{ run.number }}; must contain it
  sources:                        # 1-10
    api: { repository: shop-api, branch: main }
    web: { repository: shop-web } # no branch = the repository's default branch
  steps:                          # 1-30, run top to bottom
    - name: Build api
      type: build
      source: api                 # may be left out when there is one source
      with: { context: ., dockerfile: Dockerfile, image: shop/api }
    - name: Build web
      type: build
      source: web
      with: { image: shop/web }   # context and dockerfile default to the values above
    - name: Deploy
      type: deploy
      with:
        variable: { group: default, name: SHOP_TAG }   # optional: gets the tag, created in the group when missing
        apps: [api, web]          # 1-20 Docker applications on dockerHost, applied in this order
```

- Strict: an unknown key, a wrong type, a missing value or anything the Builds form would refuse is an error naming the
  line. At most 64,000 bytes, one YAML document. Step names and images are unique in the file.
- `${{ run.number }}` in `tag` is the only expression. With a build step it is required there, so no run writes a tag twice.
- Without a build step: no `sources`, and `tag` may be fixed (`2.5.0`); it is required when a step sets a variable.
- Hosts, repositories, variable groups and applications are written by **name** and looked up on save and again when a run
  starts. With a `variable`, every application must use `${{ vars.NAME }}`, have the group attached, and no group attached
  after it may hold the same name (its value would win). A group with scopes cannot be used.

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/pipelines` | `PipelineResponse[] { id, name, lastRun, createdBy, createdAt, updatedBy, updatedAt }`, by name | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/pipelines` | `{ yaml }` → `PipelineDetailResponse { pipeline, yaml }`; the name is the file's `metadata.name` | 400 `VALIDATION_FAILED` / `PIPELINE_INVALID`, 404 `WORKSPACE_NOT_FOUND`, 409 `PIPELINE_NAME_TAKEN` |
| POST | `/api/v1/workspaces/{ws}/pipelines/validate` | `{ yaml }` → `PipelineValidationResponse { valid, error, line, name }` (200 also for an invalid file; `line` null when the error has none) | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/pipelines/{id}` | `PipelineDetailResponse` | 404 `PIPELINE_NOT_FOUND` |
| PUT | `/api/v1/workspaces/{ws}/pipelines/{id}` | `{ yaml }` → `PipelineDetailResponse`. Another `metadata.name` renames the pipeline; an active run keeps its own copy of the file | as POST, 404 `PIPELINE_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/pipelines/{id}` | 204. Its runs go with it; the builds they started and the images stay | 404 `PIPELINE_NOT_FOUND`, 409 `PIPELINE_RUN_ACTIVE` |
| GET | `/api/v1/workspaces/{ws}/pipelines/{id}/runs?page=&pageSize=` | `PagedResponse<PipelineRunResponse>`, newest first | 400 `VALIDATION_FAILED`, 404 `PIPELINE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/pipelines/{id}/runs` | `{ commits?, confirmEnvironments? }` → `PipelineRunResponse` (queued). `commits`: source name → commit SHA (7–64 hex characters); a source left out builds the newest commit of its branch | 400 `VALIDATION_FAILED` / `PIPELINE_INVALID` (a name no longer exists) / `PIPELINE_SOURCE_UNKNOWN` / `ENVIRONMENT_CONFIRMATION_REQUIRED`, 404 `PIPELINE_NOT_FOUND`, 409 `PIPELINE_RUN_ACTIVE` |
| GET | `/api/v1/workspaces/{ws}/pipeline-runs/{runId}` | `PipelineRunDetailResponse { run, steps, yaml }`; `yaml` is the file this run executes | 404 `PIPELINE_RUN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/pipeline-runs/{runId}/cancel` | `PipelineRunResponse` (queued → cancelled at once; running → its build or application run is cancelled, then the run ends `cancelled`) | 404 `PIPELINE_RUN_NOT_FOUND`, 409 `PIPELINE_RUN_NOT_CANCELLABLE` |
| POST | `/api/v1/workspaces/{ws}/pipeline-runs/{runId}/deploy` | "Deploy this version": `{ confirmEnvironments? }` → `PipelineRunResponse` (queued), a new run of only the deploy steps of that run's own file, with its tag and host; nothing is built | 400 as a start, 404 `PIPELINE_RUN_NOT_FOUND`, 409 `PIPELINE_RUN_NOT_DEPLOYABLE` (it did not succeed, or has no deploy step) / `PIPELINE_RUN_ACTIVE` |

Permissions: create, change, delete and validate need `pipelines.edit`; starting and cancelling a run need `builds.run`
(also for a file without a build step). A file with a deploy step also needs `apps.deploy`, `variables.edit` when it sets a
variable, and `apps.deploy_protected` when an application is in a protected environment; `/deploy` needs these without
`builds.run`. All are checked when the run is started, before anything is built.

`confirmEnvironments`: the names of the protected environments the run deploys to, as typed by the user. When one is
missing the answer is 400 `ENVIRONMENT_CONFIRMATION_REQUIRED` with every name still missing in
`details.confirmEnvironments`; send those again together with the ones already typed. An
application that gets into a protected environment nobody confirmed while the run is going is not applied: the step fails.

`PIPELINE_INVALID` carries the message in `details.yaml`.

`PipelineRunResponse`: `id`, `pipelineId`, `pipelineName`, `number` (1, 2, 3… per pipeline, never reused), `tag`,
`dockerHostId`, `dockerHostName`, `sources[] { name, repositoryId, repositoryName, branch, commit }` (`commit` null until
resolved), `status` (as any run), `triggeredBy`, `queuedAt`, `startedAt`, `finishedAt`, `errorMessage`, `deployOfRunId` (the run that built the version this run deploys again; null for other runs).

`PipelineRunStepResponse`: `id`, `sequence`, `name`, `type`, `status` (`pending`, `running`, `succeeded`, `failed`,
`cancelled`, `interrupted`, `skipped`), `message` (what it waits for, or why it failed), `startedAt`, `finishedAt`,
`children[] { kind: build | docker_app, runId, label }`: one per application for a deploy step.

## How a run behaves

- One active run per pipeline. The commits of **all** sources are resolved before the first build.
- The first step that does not succeed ends the run `failed`; the steps after it are `skipped`.
- A Docker host builds one image at a time: while it is busy the step waits (its `message` says for what), at most 30 minutes.
- A deploy step sets the variable (audited, actor `System`, with the pipeline run in "updated by"), then applies each
  application and waits for it to succeed before the next. It applies the application as it is saved at that moment.
- Nothing is undone on a failure: the step's `message` lists the applications it had already applied.
- If TimeOps stops, the run ends `interrupted` and is never resumed. Start a new one.
- A build or application run started by a run is listed with the others, with `triggeredBy` = `<user> (pipeline <name> #<number>)`.

## Live updates (SignalR `/hubs/pipelines`)

`Subscribe(workspaceId, runId)` joins and returns the current `PipelineRunDetailResponse` (a run of another workspace is an
error). Events: `PipelineRunStatus(runId, PipelineRunResponse)`, `PipelineRunStep(runId, PipelineRunStepResponse)`.
`Unsubscribe(runId)` leaves. The log of a step is the log of its build: take `children[].runId` to `/hubs/builds`, or
to `/hubs/runs` (`SubscribeDocker`) for `docker_app`.
