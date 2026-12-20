import { fireEvent, screen, waitFor, within } from "@testing-library/react"
import { beforeAll, beforeEach, describe, expect, it, vi } from "vitest"

import type { DockerApp, DockerAppRun, DockerTemplate, Environment } from "@/@types/models"
import { Route } from "@/routes/_app/docker-apps/new"
import {
  dockerAppRunService,
  dockerAppService,
  dockerHostService,
  dockerTemplateService,
} from "@/services/api/docker-service"
import { environmentService } from "@/services/api/environment-service"
import { secretService } from "@/services/api/secret-service"
import { variableGroupService } from "@/services/api/variable-group-service"
import { variableService } from "@/services/api/variable-service"
import { workspaceService } from "@/services/api/workspace-service"
import { apiError, renderRoute } from "@/test/render"

const template = {
  name: "demo",
  title: "Demo",
  description: "A template without inputs",
  version: 1,
  category: null,
  icon: null,
  inputs: [],
} as DockerTemplate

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
  vi.spyOn(environmentService, "matchDockerHost").mockResolvedValue({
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
  vi.spyOn(dockerHostService, "getList").mockResolvedValue([
    { id: "host-1", name: "docker-1" },
  ] as never)
  vi.spyOn(dockerTemplateService, "getList").mockResolvedValue([template])
  vi.spyOn(environmentService, "getList").mockResolvedValue([])
  vi.spyOn(secretService, "getList").mockResolvedValue([])
  vi.spyOn(variableService, "getList").mockResolvedValue([])
  vi.spyOn(variableGroupService, "getList").mockResolvedValue([])
  vi.spyOn(dockerAppService, "create").mockResolvedValue({ id: "app-1" } as DockerApp)
  vi.spyOn(dockerAppRunService, "start").mockResolvedValue({ id: "run-1" } as DockerAppRun)
})

async function openForm(source: "template" | "compose") {
  const { router } = renderRoute(Route, "/docker-apps/new")
  await screen.findByRole("button", { name: "Create & apply" })
  if (source === "compose") {
    fireEvent.click(screen.getByRole("radio", { name: /Compose file/ }))
    fireEvent.change(await screen.findByLabelText("Name"), { target: { value: "demo" } })
  }
  return router
}

const click = (name: string) => fireEvent.click(screen.getByRole("button", { name }))

describe.each(["template", "compose"] as const)("New Docker app from a %s", (source) => {
  it("Create & apply creates the app, starts an apply and opens the run", async () => {
    const router = await openForm(source)

    click("Create & apply")

    await waitFor(() => expect(router.state.location.pathname).toBe("/docker-app-runs/run-1"))
    expect(dockerAppService.create).toHaveBeenCalledWith(
      "ws-1",
      expect.objectContaining({
        name: "demo",
        dockerHostId: "host-1",
        ...(source === "template" ? { template: "demo", compose: null } : {}),
      })
    )
    expect(dockerAppRunService.start).toHaveBeenCalledWith("ws-1", "app-1", {
      mode: "apply",
      fromRunId: null,
      confirmEnvironment: null,
    })
  })

  it("Create & plan starts a plan", async () => {
    const router = await openForm(source)

    click("Create & plan")

    await waitFor(() => expect(router.state.location.pathname).toBe("/docker-app-runs/run-1"))
    expect(dockerAppRunService.start).toHaveBeenCalledWith(
      "ws-1",
      "app-1",
      expect.objectContaining({ mode: "plan" })
    )
  })

  it("Create draft starts no run and opens the app", async () => {
    const router = await openForm(source)

    click("Create draft")

    await waitFor(() => expect(router.state.location.pathname).toBe("/docker-apps/app-1"))
    expect(dockerAppRunService.start).not.toHaveBeenCalled()
  })

  it("asks for a protected environment's name before creating", async () => {
    prefillProduction()
    const router = await openForm(source)
    await screen.findByText("production")

    click("Create & apply")

    const dialog = within(await screen.findByRole("dialog"))
    expect(dockerAppService.create).not.toHaveBeenCalled()
    fireEvent.change(dialog.getByLabelText("Type production to confirm"), {
      target: { value: "production" },
    })
    fireEvent.click(dialog.getByRole("button", { name: "Create & apply" }))

    await waitFor(() => expect(router.state.location.pathname).toBe("/docker-app-runs/run-1"))
    expect(dockerAppRunService.start).toHaveBeenCalledWith("ws-1", "app-1", {
      mode: "apply",
      fromRunId: null,
      confirmEnvironment: "production",
    })
  })

  it("opens the app when the host is busy", async () => {
    vi.spyOn(dockerAppRunService, "start").mockRejectedValue(apiError(409, "DOCKER_APP_HOST_BUSY"))
    const router = await openForm(source)

    click("Create & apply")

    await waitFor(() => expect(router.state.location.pathname).toBe("/docker-apps/app-1"))
  })

  it("stays on the form with the message when the name is taken", async () => {
    vi.spyOn(dockerAppService, "create").mockRejectedValue(
      apiError(409, "DOCKER_APP_NAME_TAKEN", "The name is taken.")
    )
    const router = await openForm(source)

    click("Create & apply")

    expect(await screen.findByText("The name is taken.")).toBeTruthy()
    expect(router.state.location.pathname).toBe("/docker-apps/new")
    expect(dockerAppRunService.start).not.toHaveBeenCalled()
  })
})

it("Enter in the compose form plans and never applies", async () => {
  await openForm("compose")

  fireEvent.submit(screen.getByLabelText("Name").closest("form")!)

  await waitFor(() => expect(dockerAppRunService.start).toHaveBeenCalledOnce())
  expect(dockerAppRunService.start).toHaveBeenCalledWith(
    "ws-1",
    "app-1",
    expect.objectContaining({ mode: "plan" })
  )
})
