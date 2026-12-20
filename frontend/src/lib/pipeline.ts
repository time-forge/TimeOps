import type { PipelineRunStep } from "@/@types/models"

/** What New pipeline starts from; the names are placeholders the Api's check points at. */
export const PIPELINE_STARTER = `apiVersion: timeops/v1
kind: Pipeline
metadata:
  name: my-app
spec:
  # The Docker host that builds the images (and runs them).
  dockerHost: server-1
  # Every image of a run gets this tag.
  tag: 1.0.\${{ run.number }}
  sources:
    app: { repository: my-app, branch: main }
  steps:
    - name: Build app
      type: build
      source: app
      with:
        context: .
        dockerfile: Dockerfile
        image: my-app
`

/** The step whose log the run page shows until the user picks one: the one running, else the last that did something. */
export const followedStep = (steps: PipelineRunStep[]): PipelineRunStep | undefined =>
  steps.find((s) => s.status === "running") ??
  steps.filter((s) => s.status !== "pending" && s.status !== "skipped").at(-1) ??
  steps[0]
