import { fireEvent, screen, waitFor } from "@testing-library/react"
import { afterEach, describe, expect, it, vi } from "vitest"

import type { Workspace } from "@/@types/models"
import { CreateWorkspaceDialog } from "@/components/workspaces/create-workspace-dialog"
import { workspaceService } from "@/services/api/workspace-service"
import { apiError, renderWithQuery } from "@/test/render"

afterEach(() => vi.restoreAllMocks())

const created = {
  id: "id-1",
  name: "Team A",
  slug: "team-a",
  role: "admin",
} as unknown as Workspace

function renderDialog() {
  const onCreated = vi.fn()
  renderWithQuery(<CreateWorkspaceDialog onClose={() => {}} onCreated={onCreated} />)
  return { onCreated }
}

const type = (label: RegExp, value: string) =>
  fireEvent.change(screen.getByLabelText(label), { target: { value } })

describe("CreateWorkspaceDialog", () => {
  it("sends trimmed values, an empty slug as null, and reports the new workspace", async () => {
    const create = vi.spyOn(workspaceService, "create").mockResolvedValue(created)
    const { onCreated } = renderDialog()

    type(/^name/i, "  Team A  ")
    type(/^description/i, "   ")
    fireEvent.click(screen.getByRole("button", { name: "Create workspace" }))

    await waitFor(() => expect(onCreated).toHaveBeenCalledWith(created))
    expect(create.mock.calls[0][0]).toEqual({ name: "Team A", slug: null, description: null })
  })

  it("refuses a slug the Api would refuse, before calling it", async () => {
    const create = vi.spyOn(workspaceService, "create")
    renderDialog()

    type(/^name/i, "Team A")
    type(/^slug/i, "Team_A")
    fireEvent.click(screen.getByRole("button", { name: "Create workspace" }))

    expect(await screen.findByText(/lowercase letters, digits and hyphens/i)).toBeTruthy()
    expect(create).not.toHaveBeenCalled()
  })

  it("refuses an empty name", async () => {
    const create = vi.spyOn(workspaceService, "create")
    renderDialog()

    fireEvent.click(screen.getByRole("button", { name: "Create workspace" }))

    expect(await screen.findByText("Enter a name.")).toBeTruthy()
    expect(create).not.toHaveBeenCalled()
  })

  it("shows a taken slug on the slug field", async () => {
    vi.spyOn(workspaceService, "create").mockRejectedValue(
      apiError(
        409,
        "WORKSPACE_SLUG_TAKEN",
        "The slug 'team-a' is already used by another workspace."
      )
    )
    const { onCreated } = renderDialog()

    type(/^name/i, "Team A")
    type(/^slug/i, "team-a")
    fireEvent.click(screen.getByRole("button", { name: "Create workspace" }))

    expect(await screen.findByText(/already used by another workspace/)).toBeTruthy()
    expect(screen.getByLabelText(/^slug/i).getAttribute("aria-invalid")).toBe("true")
    expect(onCreated).not.toHaveBeenCalled()
  })
})
