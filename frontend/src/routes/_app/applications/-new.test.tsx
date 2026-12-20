import { fireEvent, screen, waitFor, within } from "@testing-library/react"
import { beforeAll, beforeEach, expect, it, vi } from "vitest"

import type { App, AppRun, Environment } from "@/@types/models"
import { Route } from "@/routes/_app/applications/new"
import { appRunService, appService } from "@/services/api/app-service"
import { clusterService } from "@/services/api/cluster-service"
import { environmentService } from "@/services/api/environment-service"
import { secretService } from "@/services/api/secret-service"
import { variableGroupService } from "@/services/api/variable-group-service"
import { variableService } from "@/services/api/variable-service"
import { workspaceService } from "@/services/api/workspace-service"
import { apiError, renderRoute } from "@/test/render"

const production = {
  id: "env-prod",
  name: "production",
  description: null,
  color: "red",
  protected: true,
  rules: [],
} as unknown as Environment

/** The place's rules (evaluated by the Api) pre-fill the protected environment. */
function prefillProduction() {
  vi.spyOn(environmentService, "getList").mockResolvedValue([production])
  vi.spyOn(environmentService, "match").mockResolvedValue({
    defaultEnvironmentId: production.id,
    allowedEnvironmentIds: [],
  })
}

// CodeMirror measures text; jsdom has no layout.
beforeAll(() => {
  Range.prototype.getClientRects = () => [] as unknown as DOMRectList
})

beforeEach(() => {
  vi.restoreAllMocks()
  vi.spyOn(workspaceService, "getList").mockResolvedValue([{ id: "ws-1", name: "main" }] as never)
  vi.spyOn(clusterService, "getList").mockResolvedValue([{ id: "c-1", name: "k3s" }] as never)
  vi.spyOn(environmentService, "getList").mockResolvedValue([])
  vi.spyOn(secretService, "getList").mockResolvedValue([])
  vi.spyOn(variableService, "getList").mockResolvedValue([])
  vi.spyOn(variableGroupService, "getList").mockResolvedValue([])
  vi.spyOn(appService, "create").mockResolvedValue({ id: "app-1" } as App)
  vi.spyOn(appRunService, "start").mockResolvedValue({ id: "run-1" } as AppRun)
})

/** The form as the Charts page opens it (chart pre-filled), with a name and a namespace. */
async function openForm() {
  const { router } = renderRoute(
    Route,
    "/applications/new?repoUrl=https%3A%2F%2Fcharts.example.com&chart=shop&version=1.0.0"
  )
  fireEvent.change(await screen.findByLabelText("Name"), { target: { value: "shop" } })
  fireEvent.change(screen.getByLabelText("Namespace"), { target: { value: "shop" } })
  return router
}

const click = (name: string) => fireEvent.click(screen.getByRole("button", { name }))

it("Create & apply creates the application, starts an apply and opens the run", async () => {
  const router = await openForm()

  click("Create & apply")

  await waitFor(() => expect(router.state.location.pathname).toBe("/application-runs/run-1"))
  expect(appService.create).toHaveBeenCalledWith(
    "ws-1",
    expect.objectContaining({ clusterId: "c-1", name: "shop", namespace: "shop", chart: "shop" })
  )
  expect(appRunService.start).toHaveBeenCalledWith("ws-1", "app-1", {
    mode: "apply",
    fromRunId: null,
    confirmEnvironment: null,
  })
})

it("Create draft starts no run and opens the application", async () => {
  const router = await openForm()

  click("Create draft")

  await waitFor(() => expect(router.state.location.pathname).toBe("/applications/app-1"))
  expect(appRunService.start).not.toHaveBeenCalled()
})

it.each(["button", "Enter"])(
  "plans with Create & plan or Enter, never applies (%s)",
  async (by) => {
    const router = await openForm()

    if (by === "button") click("Create & plan")
    else fireEvent.submit(screen.getByLabelText("Name").closest("form")!)

    await waitFor(() => expect(router.state.location.pathname).toBe("/application-runs/run-1"))
    expect(appRunService.start).toHaveBeenCalledWith(
      "ws-1",
      "app-1",
      expect.objectContaining({ mode: "plan" })
    )
  }
)

it("asks for a protected environment's name; Cancel creates nothing", async () => {
  prefillProduction()
  const router = await openForm()
  await screen.findByText("production")

  click("Create & apply")
  fireEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Cancel" }))
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull())
  expect(appService.create).not.toHaveBeenCalled()

  click("Create & apply")
  const dialog = within(await screen.findByRole("dialog"))
  fireEvent.change(dialog.getByLabelText("Type production to confirm"), {
    target: { value: "production" },
  })
  fireEvent.click(dialog.getByRole("button", { name: "Create & apply" }))

  await waitFor(() => expect(router.state.location.pathname).toBe("/application-runs/run-1"))
  expect(appRunService.start).toHaveBeenCalledWith("ws-1", "app-1", {
    mode: "apply",
    fromRunId: null,
    confirmEnvironment: "production",
  })
})

it("opens the application when the run cannot start", async () => {
  vi.spyOn(appRunService, "start").mockRejectedValue(apiError(409, "APP_CLUSTER_BUSY"))
  const router = await openForm()

  click("Create & apply")

  await waitFor(() => expect(router.state.location.pathname).toBe("/applications/app-1"))
})
