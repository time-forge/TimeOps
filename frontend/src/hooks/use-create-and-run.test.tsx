import { fireEvent, screen, waitFor, within } from "@testing-library/react"
import { beforeEach, expect, it, vi } from "vitest"

import type { Environment } from "@/@types/models"
import { CreateActions } from "@/components/shared/create-actions"
import { useCreateAndRun } from "@/hooks/use-create-and-run"
import type { CreateAction } from "@/lib/create-action"
import { environmentService } from "@/services/api/environment-service"
import { apiError, renderWithQuery } from "@/test/render"

const environment = (over: Partial<Environment>) =>
  ({ id: "env-dev", name: "dev", protected: false, ...over }) as Environment

const startRun = vi.fn()
const openRun = vi.fn()
const openApp = vi.fn()
const create = vi.fn()

beforeEach(() => {
  vi.restoreAllMocks()
  startRun.mockReset().mockResolvedValue({ id: "run-1" })
  openRun.mockReset().mockResolvedValue(undefined)
  openApp.mockReset().mockResolvedValue(undefined)
  create.mockReset().mockResolvedValue({ id: "app-1" })
  vi.spyOn(environmentService, "getList").mockResolvedValue([
    environment({}),
    environment({ id: "env-prod", name: "production", protected: true }),
  ])
})

/** A form's buttons wired to the hook, as the new-application pages use them. */
function Harness({ environmentId }: { environmentId: string | null }) {
  const { submit, confirmDialog } = useCreateAndRun({
    workspaceId: "ws-1",
    startRun,
    openRun,
    openApp,
  })
  return (
    <>
      <CreateActions
        isPending={false}
        onAction={(action: CreateAction) => void submit(action, environmentId, create)}
      />
      {confirmDialog}
    </>
  )
}

async function render(environmentId: string | null = null) {
  renderWithQuery(<Harness environmentId={environmentId} />)
  // The environments are read before the first click, as the page has them by the time the form is filled.
  await waitFor(() => expect(environmentService.getList).toHaveBeenCalled())
}

it("offers Create draft, Create & plan and Create & apply, apply being the primary action", async () => {
  await render()

  const buttons = screen.getAllByRole("button").map((b) => b.textContent)
  expect(buttons).toEqual(["Create draft", "Create & plan", "Create & apply"])
})

it("Create draft only creates, then opens the application", async () => {
  await render()

  fireEvent.click(screen.getByRole("button", { name: "Create draft" }))

  await waitFor(() => expect(openApp).toHaveBeenCalledWith("app-1"))
  expect(create).toHaveBeenCalledOnce()
  expect(startRun).not.toHaveBeenCalled()
})

it("Create & plan starts a plan and opens its run", async () => {
  await render("env-dev")

  fireEvent.click(screen.getByRole("button", { name: "Create & plan" }))

  await waitFor(() => expect(openRun).toHaveBeenCalledWith("run-1"))
  expect(startRun).toHaveBeenCalledWith("app-1", {
    mode: "plan",
    fromRunId: null,
    confirmEnvironment: "dev",
  })
})

it("Create & apply starts an apply right away and opens its run", async () => {
  await render()

  fireEvent.click(screen.getByRole("button", { name: "Create & apply" }))

  await waitFor(() => expect(openRun).toHaveBeenCalledWith("run-1"))
  expect(startRun).toHaveBeenCalledWith("app-1", {
    mode: "apply",
    fromRunId: null,
    confirmEnvironment: null,
  })
  expect(screen.queryByRole("dialog")).toBeNull()
})

it("asks for a protected environment's name before creating anything, and sends it", async () => {
  await render("env-prod")

  fireEvent.click(screen.getByRole("button", { name: "Create & apply" }))

  const dialog = await screen.findByRole("dialog")
  expect(create).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText("Type production to confirm"), {
    target: { value: "production" },
  })
  fireEvent.click(within(dialog).getByRole("button", { name: "Create & apply" }))

  await waitFor(() => expect(openRun).toHaveBeenCalledWith("run-1"))
  expect(create).toHaveBeenCalledOnce()
  expect(startRun).toHaveBeenCalledWith("app-1", {
    mode: "apply",
    fromRunId: null,
    confirmEnvironment: "production",
  })
})

it("creates nothing when the protected environment's confirmation is cancelled", async () => {
  await render("env-prod")

  fireEvent.click(screen.getByRole("button", { name: "Create & apply" }))
  await screen.findByRole("dialog")
  fireEvent.click(screen.getByRole("button", { name: "Cancel" }))

  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull())
  expect(create).not.toHaveBeenCalled()
  expect(startRun).not.toHaveBeenCalled()
})

it("opens the application when the run cannot start (it exists by then)", async () => {
  startRun.mockRejectedValue(apiError(409, "DOCKER_APP_HOST_BUSY"))
  await render()

  fireEvent.click(screen.getByRole("button", { name: "Create & apply" }))

  await waitFor(() => expect(openApp).toHaveBeenCalledWith("app-1"))
  expect(openRun).not.toHaveBeenCalled()
})

it("lets a failed create reach the form (nothing opened, no run)", async () => {
  create.mockRejectedValue(apiError(400, "VALIDATION_FAILED"))
  const errors: unknown[] = []
  function Catching() {
    const { submit } = useCreateAndRun({ workspaceId: "ws-1", startRun, openRun, openApp })
    return (
      <CreateActions
        isPending={false}
        onAction={(action) =>
          void submit(action, null, create).catch((e: unknown) => errors.push(e))
        }
      />
    )
  }
  renderWithQuery(<Catching />)

  fireEvent.click(screen.getByRole("button", { name: "Create & apply" }))

  await waitFor(() => expect(errors).toHaveLength(1))
  expect(startRun).not.toHaveBeenCalled()
  expect(openApp).not.toHaveBeenCalled()
})
