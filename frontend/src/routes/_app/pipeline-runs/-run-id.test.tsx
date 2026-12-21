import { fireEvent, screen, waitFor } from "@testing-library/react"
import { beforeEach, expect, it, vi } from "vitest"

import type { PipelineRunDetail, PipelineRunStep } from "@/@types/models"
import { PIPELINE_QUERY_KEYS } from "@/hooks/api/use-pipeline"
import { Route } from "@/routes/_app/pipeline-runs/$runId"
import { dockerAppRunService } from "@/services/api/docker-service"
import { pipelineRunService } from "@/services/api/pipeline-service"
import { workspaceService } from "@/services/api/workspace-service"
import { renderRoute } from "@/test/render"

const hub = vi.hoisted(() => ({
  handlers: {} as Record<string, (id: string, payload: unknown) => void>,
  current: undefined as unknown,
}))
vi.mock("@/lib/signalr", () => ({
  createHubConnection: () => ({
    state: "Disconnected",
    on: (name: string, handler: (id: string, payload: unknown) => void) => {
      hub.handlers[name] = handler
    },
    onreconnected: () => undefined,
    onclose: () => undefined,
    start: () => Promise.resolve(),
    stop: () => Promise.resolve(),
    invoke: () => Promise.resolve(hub.current),
  }),
}))

// The terminal needs a canvas, which jsdom does not have.
vi.mock("@/components/runs/run-log", () => ({ RunLog: () => null }))

const step = (over: Partial<PipelineRunStep>): PipelineRunStep => ({
  id: "s-1",
  sequence: 1,
  name: "Build api",
  type: "build",
  status: "pending",
  message: null,
  startedAt: null,
  finishedAt: null,
  children: [],
  ...over,
})

const detail = (
  status: PipelineRunDetail["run"]["status"],
  steps: PipelineRunStep[]
): PipelineRunDetail => ({
  run: {
    id: "run-1",
    pipelineId: "p-1",
    pipelineName: "shop",
    number: 1,
    tag: "1.4.1",
    dockerHostId: "h-1",
    dockerHostName: "server-1",
    sources: [],
    status,
    triggeredBy: "ada",
    queuedAt: "2026-12-20T00:00:00Z",
    startedAt: null,
    finishedAt: null,
    errorMessage: null,
    deployOfRunId: null,
  },
  steps,
  yaml: "",
})

const waiting = "Waiting: Docker host 'server-1' is building 'other'."

function open(value: PipelineRunDetail) {
  hub.current = value
  vi.spyOn(pipelineRunService, "getById").mockResolvedValue(value)
  vi.spyOn(Route, "useParams").mockReturnValue({ runId: "run-1" } as never)
  return renderRoute(Route, "/pipeline-runs/run-1")
}

beforeEach(() => {
  vi.restoreAllMocks()
  vi.spyOn(workspaceService, "getList").mockResolvedValue([{ id: "ws-1", name: "main" }] as never)
})

it("follows the running step and changes with the live events", async () => {
  const { queryClient } = open(
    detail("running", [
      step({ status: "running", message: waiting }),
      step({ id: "s-2", sequence: 2, name: "Build web" }),
    ])
  )

  expect((await screen.findAllByText(waiting)).length).toBe(2) // in the list and instead of the log
  await waitFor(() => expect(hub.handlers.PipelineRunStep).toBeTruthy())
  hub.handlers.PipelineRunStep("another-run", step({ name: "Not this run" }))
  hub.handlers.PipelineRunStep("run-1", step({ status: "cancelled" }))
  hub.handlers.PipelineRunStatus("run-1", { ...detail("cancelled", []).run })

  expect(await screen.findByRole("button", { name: "Run again" })).toBeTruthy()
  expect(screen.queryByText(waiting)).toBeNull()
  expect(screen.queryByText("Not this run")).toBeNull()
  const cached = queryClient.getQueryData<PipelineRunDetail>(
    PIPELINE_QUERY_KEYS.UseGetPipelineRunById("ws-1", "run-1")
  )
  expect(cached?.steps.map((s) => s.status)).toEqual(["cancelled", "pending"])
})

it("shows a step the user picks, and cancels only after a confirmation", async () => {
  const cancel = vi.spyOn(pipelineRunService, "cancel").mockResolvedValue(detail("running", []).run)
  open(
    detail("running", [
      step({ status: "running", message: waiting }),
      step({ id: "s-2", sequence: 2, name: "Build web" }),
    ])
  )

  fireEvent.click(await screen.findByRole("button", { name: /Build web/ }))
  expect(screen.getByText("This step has not started yet.")).toBeTruthy()

  fireEvent.click(screen.getByRole("button", { name: "Cancel run" }))
  expect(cancel).not.toHaveBeenCalled()
  const buttons = await screen.findAllByRole("button", { name: "Cancel run", hidden: true })
  fireEvent.click(buttons[buttons.length - 1])
  await waitFor(() => expect(cancel).toHaveBeenCalledWith("ws-1", "run-1"))
})

const deployStep = (over: Partial<PipelineRunStep> = {}) =>
  step({ id: "s-2", sequence: 2, name: "Deploy", type: "deploy", status: "succeeded", ...over })

it("deploys the version of a run again only after a confirmation", async () => {
  const built = detail("succeeded", [step({ status: "succeeded" }), deployStep()])
  const deploy = vi
    .spyOn(pipelineRunService, "deploy")
    .mockResolvedValue({ ...built.run, id: "run-2", number: 2, deployOfRunId: "run-1" })
  const start = vi.spyOn(pipelineRunService, "start")
  const { router } = open(built)

  fireEvent.click(await screen.findByRole("button", { name: "Deploy this version" }))
  expect(await screen.findByText(/Nothing is built/)).toBeTruthy()
  expect(deploy).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole("button", { name: "Deploy" }))

  await waitFor(() => expect(router.state.location.pathname).toBe("/pipeline-runs/run-2"))
  expect(deploy).toHaveBeenCalledWith("ws-1", "run-1", [])
  expect(start).not.toHaveBeenCalled()
})

it.each([
  ["it only built", detail("succeeded", [step({ status: "succeeded" })])],
  [
    "it failed",
    detail("failed", [step({ status: "succeeded" }), deployStep({ status: "failed" })]),
  ],
])("does not offer the version of a run when %s", async (_, value) => {
  open(value)
  expect(await screen.findByRole("button", { name: "Run again" })).toBeTruthy()
  expect(screen.queryByRole("button", { name: "Deploy this version" })).toBeNull()
})

it("links a run that deployed an earlier version to the run that built it", async () => {
  const value = detail("succeeded", [deployStep()])
  open({ ...value, run: { ...value.run, deployOfRunId: "run-0" } })

  const link = await screen.findByRole("link", { name: "Open the run that built it" })
  expect(link.getAttribute("href")).toBe("/pipeline-runs/run-0")
  expect(screen.getByRole("button", { name: "Run pipeline" })).toBeTruthy()
})

it("shows the newest application of a deploy step, and the one the user picks", async () => {
  vi.spyOn(dockerAppRunService, "getById").mockRejectedValue(new Error("not needed"))
  vi.spyOn(dockerAppRunService, "getLogs").mockResolvedValue([])
  const child = (runId: string, label: string) => ({ kind: "docker_app" as const, runId, label })
  open(
    detail("running", [
      deployStep({ status: "running", children: [child("a-1", "api"), child("a-2", "web")] }),
    ])
  )

  const href = () => screen.getByRole("link", { name: "Open run" }).getAttribute("href")
  expect(await screen.findByRole("button", { name: "web", pressed: true })).toBeTruthy()
  expect(href()).toBe("/docker-app-runs/a-2")
  fireEvent.click(screen.getByRole("button", { name: "api" }))
  expect(href()).toBe("/docker-app-runs/a-1")
})
