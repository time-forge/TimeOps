# Pipelines phase 1 (build steps) Implementation Plan

**Goal:** A saved YAML pipeline that builds one or more images from one or more repositories, started by hand, with live
progress.

**Architecture:** The pipeline run is an ordered list of steps; a `build` step starts an ordinary build run through
`IBuildService` and waits for it, reading its status from the database. Same lease, claim and sweep as every run kind
(`LeasedRunWorker`). Logs stay with the build runs.

**Spec:** `docs/superpowers/specs/2026-12-20-pipelines-design.md` (phase 1). Executed inline, in one session.

## Global constraints

- Never commit: every change stays in the working tree.
- Limits: 64 000 bytes of YAML, 10 sources, 30 steps. Waiting for a busy host: 30 minutes.
- `tag` must contain `${{ run.number }}`; default `${{ run.number }}`. No other expression.
- One active run per pipeline (filtered unique index). Interrupted runs are never resumed.
- Tests pass on SQLite and Postgres. Strings have max lengths; no state in memory decides who runs what.
- `type: deploy` is refused in phase 1 with a message saying it is not available yet.

## Review focus

1. YAML with an alias cycle, deep nesting or a key twice: a 400 with a line, never a 500.
2. The host is busy with someone else's build: the step waits, and Cancel works while it waits.
3. Branch moves between two steps: both build the commit resolved at the start.
4. A repository or host renamed after the save: the start is refused with the missing name, no number is used.
5. Two starts at the same time: one run, the other gets 409, numbers never repeat.

## Tasks

### 1. The file
- Create `Application/Features/Pipelines/PipelineDefinition.cs`, `PipelineParser.cs`.
- `PipelineDefinition Parse(string yaml)`; throws `PipelineFormatException(message, int? line)`.
  `PipelineDefinition(Name, DockerHost, Tag, Sources, Steps)`, `string TagFor(int number)`.
- Tests: `UnitTests/Features/Pipelines/PipelineParserTests.cs`: full file, defaults, single source implied, each refusal
  above, unknown key, `triggers`, `deploy`, duplicate names, tag rules, limits.

### 2. Tables
- Create entities `Pipeline`, `PipelineRun`, `PipelineRunStep`; `IPipelineRepository`, `IPipelineRunRepository`; their EF
  configurations and repositories; migration `AddPipelines` for both providers; extend `WorkspaceDeleteTests`.

### 3. Commit of a branch
- Modify `IBuildSources`: `Task<string> ResolveAsync(Guid workspaceId, BuildSource.Repository source, CancellationToken ct)`.

### 4. Use cases
- `IPipelineService` (list, get, create, update, delete, validate), `IPipelineRunService` (start, list, get, cancel),
  `IPipelineRunExecutionService`; errors, validators, mappings; `Permissions.Pipelines.Edit`.
- `PipelineRunWorker`, `PipelinesHub` (`/hubs/pipelines`), `PipelineEndpoints`.
- Tests: `IntegrationTests/FeatureTests/PipelineTest/PipelineTests.cs`: create and names, two images one tag, numbers,
  failure skips the rest, commits fixed at the start, busy host waits, cancel stops the build, one active run, other
  workspace 404, permissions, interrupted.

### 5. Pages
- `frontend`: types from OpenAPI, service, hooks, live hook, `/pipelines`, `/pipelines/$pipelineId`, `/pipeline-runs/$runId`.

### 6. Docs and checks
- `docs/api/pipelines.md`, `docs/user-guide/pipelines.md`, `docs/database.md`, `.claude/rules/{jobs,builds,backend}.md`,
  `docs/api/permissions.md`, roadmap. Backend on both databases; frontend lint, typecheck, test, build.
