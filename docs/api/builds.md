# Builds API

A build makes a Docker image from a Dockerfile with BuildKit (`docker buildx build`) on a Docker host of the workspace.
The source is a connected repository at a revision, or a directory on the TimeOps machine inside a root the
administrator allowed (`Builds:PathRoots`). The image is loaded into that host's Docker. Design:
`docs/superpowers/specs/2026-12-12-builds-design.md` (feature), `2026-12-12-builds-engine-design.md` (engine).
Every route needs a session; enums are snake_case strings.

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| POST | `/api/v1/workspaces/{ws}/builds` | `StartBuildRequest { sourceKind, dockerHostId, repositoryId?, revision?, sourcePath?, buildMethod?, dockerfilePath?, contextPath?, imageName?, imageTag?, noCache?, timeoutSeconds? }` → `BuildRunResponse` (queued). `sourceKind` `repository` (needs `repositoryId`; `revision` default `HEAD`) or `path` (needs an absolute `sourcePath`). `contextPath` relative to the source (default `.`), `dockerfilePath` relative to the context (default `Dockerfile`), no `..` or leading `/`. `imageName` default: the repository's or directory's name in lower case; `imageTag` default: the short commit SHA (12), or `latest` for a directory. `timeoutSeconds` 60–14400 (default 1800) | 400 `VALIDATION_FAILED`, 400 `BUILD_PATH_NOT_ALLOWED` (no root configured, or the directory is missing / outside every root after resolving links), 404 `WORKSPACE_NOT_FOUND`, 404 `BUILD_REPOSITORY_NOT_FOUND`, 404 `BUILD_HOST_NOT_FOUND`, 409 `BUILD_HOST_BUSY` (another build is queued or running on the host) |
| GET | `/api/v1/workspaces/{ws}/builds?page=&pageSize=&repositoryId=&dockerHostId=&status=&sortBy=&sortDesc=` | `PagedResponse<BuildRunResponse>`, newest first. `status` a run status (`failed`); `sortBy` a field of `BuildRunResponse` (no allowlist) | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/builds/options` | `BuildOptionsResponse { pathBuildsEnabled, pathRoots }`: what the New build form offers | – |
| GET | `/api/v1/workspaces/{ws}/builds/{runId}` | `BuildRunDetailResponse { run, steps }` (steps: Fetch source, Connect, Build image) | 404 `BUILD_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/builds/{runId}/logs?afterSeq=` | stored `RunLogLine { seq, stepId, text }[]` after `afterSeq` | 404 `BUILD_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/builds/{runId}/cancel` | `BuildRunResponse` (queued → cancelled at once; running → docker on the host gets `TERM`, the build ends `cancelled`) | 404 `BUILD_NOT_FOUND`, 409 `BUILD_NOT_CANCELLABLE` |
| POST | `/api/v1/workspaces/{ws}/builds/{runId}/rebuild` | `BuildRunResponse`: a new queued build with the same inputs (`rebuildOfId` = this build; a branch revision resolves again) | 404 `BUILD_NOT_FOUND`, 400 `BUILD_PATH_NOT_ALLOWED`, 404 `BUILD_REPOSITORY_NOT_FOUND`, 404 `BUILD_HOST_NOT_FOUND`, 409 `BUILD_HOST_BUSY` |

`BuildRunResponse`: `id`, `sourceKind`, `buildMethod` (`dockerfile`), `repositoryId`, `repositoryName`, `revision`,
`sourcePath`, `commitSha`, `dockerHostId`, `dockerHostName` (snapshots: the build keeps them when the repository or
host is deleted), `dockerfilePath`, `contextPath`, `imageName`, `imageTag` (asked), `image` (`name:tag` once known),
`imageId` (`sha256:…`), `contextBytes`, `noCache`, `timeoutSeconds`, `rebuildOfId`, `status`, `triggeredBy`,
`queuedAt`, `startedAt`, `finishedAt`, `errorMessage`, `lastSeq`, `logTruncated`.

Every image a build makes carries the labels `io.timeops.build` (build id), `io.timeops.workspace`, `io.timeops.source`
(repository name or directory) and, for a repository, `org.opencontainers.image.revision` (the commit):
`docker image inspect --format '{{json .Config.Labels}}' <image>`.

After a successful build, step **Clean up images** removes older images of the same image name that this workspace's
builds made on the host, keeping the newest `Builds:ImagesToKeep` (default 3; 0 = never remove) and the one just built.
An image a container uses (running or stopped) is kept; a cleanup failure is only a log line (the build still succeeds).

A failed build's `errorMessage` is the builder's own `ERROR` line when there is one (Dockerfile step, missing base
image), else a message naming what is missing on the host (Docker, daemon access, buildx).

## Live log (SignalR `/hubs/builds`)

Same protocol as `/hubs/runs` (`docs/api/runs.md`): load the build and its stored lines over REST, then invoke
`Subscribe(workspaceId, runId, afterSeq)` (returns lines not stored yet; a build of another workspace is an error),
and keep lines by `seq`. Events: `RunLog(runId, RunLogLine)`, `RunStep(runId, RunStepResponse)`,
`BuildStatus(runId, BuildRunResponse)`. `Unsubscribe(runId)` leaves.
