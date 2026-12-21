# Pipelines phase 2 (deploy steps) Implementation Plan

**Goal:** A `deploy` step sets a variable to the run's tag and applies Docker applications; "Deploy this version" does it again
with the tag of an earlier run, without building.

**Architecture:** A deploy step starts ordinary Docker application runs, one after the other, and reads their status from the
database. Everything the user must be allowed to do is checked when the run starts, because the worker has no user.

**Spec:** `docs/superpowers/specs/2026-12-20-pipelines-design.md` (phase 2). Executed inline, in one session.

## Global constraints

- Never commit. Existing code: only `IDockerAppRunService.StartApprovedAsync` is added (approved with the spec).
- At most 20 applications per step. `variable` is optional. Names are checked on save and at the start.
- A file without build steps needs no `sources`, and its tag may be fixed (nothing is built, so nothing is overwritten).
- "Deploy this version" uses the earlier run's own file, host and tag; that run must have succeeded and have a deploy step.

## Review focus

1. An application moves into a protected environment while the images build: it is not applied, nobody confirmed it.
2. The second of three applications fails: the run says which ones are already on the new version.
3. The application reads the variable from a later group: refused on save (setting it would change nothing).
4. Cancel while an application waits for a busy host: its queued run never starts.
5. A member who may build but not deploy starts a pipeline with a deploy step: 403 before anything is built.

## Tasks

1. **File**: `PipelineStep` (base), `PipelineDeployStep(Name, Variable?, Apps)`, parser and its unit tests.
2. **Data**: `pipeline_runs.deploy_of_run_id`, `approved_environments_json`; migration `AddPipelineDeploys` for both providers.
3. **Names**: `PipelineFileReader` looks up hosts, repositories, applications and groups.
4. **Start**: permissions, protected environments (`confirmEnvironments`), `DeployAsync` + `POST /pipeline-runs/{id}/deploy`.
5. **Run**: the deploy step in `PipelineRunExecutionService`; failure message, cancel, stop.
6. **Pages**: applications of a deploy step with their logs, the name dialog, "Deploy this version".
7. **Docs and checks**: API, user guide, database, rules, roadmap; both databases; frontend checks.
