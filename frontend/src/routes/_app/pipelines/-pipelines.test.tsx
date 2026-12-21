import { fireEvent, screen, waitFor } from "@testing-library/react"
import { beforeEach, expect, it, vi } from "vitest"

import type { Pipeline, PipelineRun } from "@/@types/models"
import { Route as DetailRoute } from "@/routes/_app/pipelines/$pipelineId"
import { Route as ListRoute } from "@/routes/_app/pipelines/index"
import { Route as NewRoute } from "@/routes/_app/pipelines/new"
import { pipelineRunService, pipelineService } from "@/services/api/pipeline-service"
import { workspaceService } from "@/services/api/workspace-service"
import { apiError, renderRoute } from "@/test/render"

const run = (over: Partial<PipelineRun> = {}): PipelineRun => ({
  id: "run-12",
  pipelineId: "p-1",
  pipelineName: "shop",
  number: 12,
  tag: "1.4.12",
  dockerHostId: "h-1",
  dockerHostName: "server-1",
  sources: [],
  status: "succeeded",
  triggeredBy: "ada",
  queuedAt: "2026-12-20T00:00:00Z",
  startedAt: "2026-12-20T00:00:01Z",
  finishedAt: "2026-12-20T00:01:01Z",
  errorMessage: null,
  deployOfRunId: null,
  ...over,
})

const pipeline = (over: Partial<Pipeline> = {}): Pipeline => ({
  id: "p-1",
  name: "shop",
  lastRun: run(),
  createdBy: "ada",
  createdAt: "2026-12-20T00:00:00Z",
  updatedBy: null,
  updatedAt: null,
  ...over,
})

beforeEach(() => {
  vi.restoreAllMocks()
  vi.spyOn(workspaceService, "getList").mockResolvedValue([{ id: "ws-1", name: "main" }] as never)
  vi.spyOn(pipelineService, "validate").mockResolvedValue({
    valid: true,
    error: null,
    line: null,
    name: "shop",
  })
})

it("starts a pipeline from the list and opens its run", async () => {
  vi.spyOn(pipelineService, "getList").mockResolvedValue([pipeline()])
  const start = vi.spyOn(pipelineRunService, "start").mockResolvedValue(run({ id: "run-13" }))
  const { router } = renderRoute(ListRoute, "/pipelines")

  expect(await screen.findByText("1.4.12")).toBeTruthy()
  fireEvent.click(screen.getByRole("button", { name: "Run shop" }))

  await waitFor(() => expect(router.state.location.pathname).toBe("/pipeline-runs/run-13"))
  expect(start).toHaveBeenCalledWith("ws-1", "p-1", [])
})

/** What the Api answers until every protected environment is typed. */
const confirmationRequired = (...confirmEnvironments: string[]) => {
  const error = apiError(400, "ENVIRONMENT_CONFIRMATION_REQUIRED", "Type the name to confirm.")
  error.response!.data.error.details = { confirmEnvironments }
  return error
}

it("asks for each protected environment, then starts the run with the names", async () => {
  vi.spyOn(pipelineService, "getList").mockResolvedValue([pipeline()])
  const start = vi
    .spyOn(pipelineRunService, "start")
    .mockRejectedValueOnce(confirmationRequired("prod-eu", "prod-us"))
    .mockResolvedValue(run({ id: "run-13" }))
  const { router } = renderRoute(ListRoute, "/pipelines")
  fireEvent.click(await screen.findByRole("button", { name: "Run shop" }))

  for (const name of ["prod-eu", "prod-us"]) {
    const input = await screen.findByLabelText(`Type ${name} to confirm`)
    expect(input).toHaveProperty("value", "")
    expect(screen.getByRole("button", { name: "Deploy" })).toHaveProperty("disabled", true)
    fireEvent.change(input, { target: { value: name } })
    expect(start).toHaveBeenCalledTimes(1)
    fireEvent.click(screen.getByRole("button", { name: "Deploy" }))
  }

  await waitFor(() => expect(router.state.location.pathname).toBe("/pipeline-runs/run-13"))
  expect(start.mock.calls).toEqual([
    ["ws-1", "p-1", []],
    ["ws-1", "p-1", ["prod-eu", "prod-us"]],
  ])
})

it("keeps the names already typed when another environment became protected meanwhile", async () => {
  vi.spyOn(pipelineService, "getList").mockResolvedValue([pipeline()])
  const start = vi
    .spyOn(pipelineRunService, "start")
    .mockRejectedValueOnce(confirmationRequired("prod-eu"))
    .mockRejectedValueOnce(confirmationRequired("prod-us")) // the Api names only what is still missing
    .mockResolvedValue(run({ id: "run-13" }))
  const { router } = renderRoute(ListRoute, "/pipelines")
  fireEvent.click(await screen.findByRole("button", { name: "Run shop" }))

  for (const name of ["prod-eu", "prod-us"]) {
    fireEvent.change(await screen.findByLabelText(`Type ${name} to confirm`), {
      target: { value: name },
    })
    fireEvent.click(screen.getByRole("button", { name: "Deploy" }))
  }

  await waitFor(() => expect(router.state.location.pathname).toBe("/pipeline-runs/run-13"))
  expect(start).toHaveBeenLastCalledWith("ws-1", "p-1", ["prod-eu", "prod-us"])
})

it("starts nothing when the confirmation is closed", async () => {
  vi.spyOn(pipelineService, "getList").mockResolvedValue([pipeline()])
  const start = vi
    .spyOn(pipelineRunService, "start")
    .mockRejectedValue(confirmationRequired("prod"))
  renderRoute(ListRoute, "/pipelines")
  fireEvent.click(await screen.findByRole("button", { name: "Run shop" }))
  await screen.findByLabelText("Type prod to confirm")

  fireEvent.click(screen.getByRole("button", { name: "Cancel" }))

  await waitFor(() => expect(screen.queryByLabelText("Type prod to confirm")).toBeNull())
  expect(start).toHaveBeenCalledTimes(1)
})

it("offers neither Run nor Delete while a run is in progress", async () => {
  vi.spyOn(pipelineService, "getList").mockResolvedValue([
    pipeline({ lastRun: run({ status: "running", finishedAt: null }) }),
  ])
  renderRoute(ListRoute, "/pipelines")

  expect(await screen.findByRole("button", { name: "Run shop" })).toHaveProperty("disabled", true)
  expect(screen.getByRole("button", { name: "Delete shop" })).toHaveProperty("disabled", true)
})

it("shows what the Api's check says about the file, with its line", async () => {
  vi.spyOn(pipelineService, "validate").mockResolvedValue({
    valid: false,
    error: "spec.dockerHost is required",
    line: 6,
    name: null,
  })
  renderRoute(NewRoute, "/pipelines/new")

  expect((await screen.findByRole("alert")).textContent).toBe("Line 6: spec.dockerHost is required")
})

it("stays on the page with the message when the save is refused", async () => {
  vi.spyOn(pipelineService, "create").mockRejectedValue(
    apiError(409, "PIPELINE_NAME_TAKEN", "A pipeline named 'my-app' already exists.")
  )
  const { router } = renderRoute(NewRoute, "/pipelines/new")

  // Enabled once the workspace is loaded.
  const create = await screen.findByRole("button", { name: "Create pipeline" })
  await waitFor(() => expect(create).toHaveProperty("disabled", false))
  fireEvent.click(create)

  expect(await screen.findByText("A pipeline named 'my-app' already exists.")).toBeTruthy()
  expect(router.state.location.pathname).toBe("/pipelines/new")
})

it("lists the runs of a pipeline with the commits they built", async () => {
  vi.spyOn(pipelineService, "getById").mockResolvedValue({ pipeline: pipeline(), yaml: "kind: x" })
  vi.spyOn(pipelineRunService, "getList").mockResolvedValue({
    items: [
      run({
        sources: [
          {
            name: "api",
            repositoryId: "r-1",
            repositoryName: "shop-api",
            branch: "main",
            commit: "a1b2c3d4e5f6",
          },
        ],
      }),
    ],
    total: 1,
    page: 1,
    pageSize: 25,
  })
  // The page reads its id from the path, which a route rendered alone does not have.
  vi.spyOn(DetailRoute, "useParams").mockReturnValue({ pipelineId: "p-1" } as never)
  renderRoute(DetailRoute, "/pipelines/p-1")

  expect(await screen.findByRole("link", { name: "#12" })).toBeTruthy()
  expect(screen.getByText("api a1b2c3d")).toBeTruthy()
})
