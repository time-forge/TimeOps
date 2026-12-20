# Pipelines API

A pipeline is a saved YAML file that builds one or more images from connected repositories, all under one tag. A
**pipeline run** executes it: it fixes the commit of every source, then starts ordinary builds (`docs/api/builds.md`) one
after the other on the file's Docker host. Design: `docs/superpowers/specs/2026-12-20-pipelines-design.md` (phase 1:
`build` steps). Every route needs a session; enums are snake_case strings.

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
```

- Strict: an unknown key, a wrong type, a missing value or anything the Builds form would refuse is an error naming the
  line. At most 64,000 bytes, one YAML document. Step names and images are unique in the file.
- `${{ run.number }}` in `tag` is the only expression. It is required there so that no run writes a tag twice.
- `type: deploy` is refused until phase 2.
- Hosts and repositories are written by **name** and looked up on save and again when a run starts.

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
| POST | `/api/v1/workspaces/{ws}/pipelines/{id}/runs` | `{ commits? }` → `PipelineRunResponse` (queued). `commits`: source name → commit SHA (7–64 hex characters); a source left out builds the newest commit of its branch | 400 `VALIDATION_FAILED` / `PIPELINE_INVALID` (a name no longer exists) / `PIPELINE_SOURCE_UNKNOWN`, 404 `PIPELINE_NOT_FOUND`, 409 `PIPELINE_RUN_ACTIVE` |
| GET | `/api/v1/workspaces/{ws}/pipeline-runs/{runId}` | `PipelineRunDetailResponse { run, steps, yaml }`; `yaml` is the file this run executes | 404 `PIPELINE_RUN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/pipeline-runs/{runId}/cancel` | `PipelineRunResponse` (queued → cancelled at once; running → its build is cancelled, then the run ends `cancelled`) | 404 `PIPELINE_RUN_NOT_FOUND`, 409 `PIPELINE_RUN_NOT_CANCELLABLE` |

Permissions: create, change, delete and validate need `pipelines.edit`; starting and cancelling a run need `builds.run`.
`PIPELINE_INVALID` carries the message in `details.yaml`.

`PipelineRunResponse`: `id`, `pipelineId`, `pipelineName`, `number` (1, 2, 3… per pipeline, never reused), `tag`,
`dockerHostId`, `dockerHostName`, `sources[] { name, repositoryId, repositoryName, branch, commit }` (`commit` null until
resolved), `status` (as any run), `triggeredBy`, `queuedAt`, `startedAt`, `finishedAt`, `errorMessage`.

`PipelineRunStepResponse`: `id`, `sequence`, `name`, `type`, `status` (`pending`, `running`, `succeeded`, `failed`,
`cancelled`, `interrupted`, `skipped`), `message` (what it waits for, or why it failed), `startedAt`, `finishedAt`,
`children[] { kind: build, runId, label }`.

## How a run behaves

- One active run per pipeline. The commits of **all** sources are resolved before the first build.
- The first step that does not succeed ends the run `failed`; the steps after it are `skipped`.
- A Docker host builds one image at a time: while it is busy the step waits (its `message` says for what), at most 30 minutes.
- If TimeOps stops, the run ends `interrupted` and is never resumed. Start a new one.
- A build started by a run is listed under Builds with `triggeredBy` = `<user> (pipeline <name> #<number>)`.

## Live updates (SignalR `/hubs/pipelines`)

`Subscribe(workspaceId, runId)` joins and returns the current `PipelineRunDetailResponse` (a run of another workspace is an
error). Events: `PipelineRunStatus(runId, PipelineRunResponse)`, `PipelineRunStep(runId, PipelineRunStepResponse)`.
`Unsubscribe(runId)` leaves. The log of a step is the log of its build: take `children[].runId` to `/hubs/builds`.
