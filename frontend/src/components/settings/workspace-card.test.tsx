import { fireEvent, screen, waitFor } from "@testing-library/react"
import { afterEach, describe, expect, it, vi } from "vitest"

import type { Workspace } from "@/@types/models"
import { WorkspaceCard } from "@/components/settings/workspace-card"
import { workspaceService } from "@/services/api/workspace-service"
import { apiError, renderWithQuery } from "@/test/render"

afterEach(() => vi.restoreAllMocks())

const ws = (slug: string, name = "Team A") =>
  ({ id: `id-${slug}`, name, slug, description: null, role: "admin" }) as unknown as Workspace

function renderCard(workspace: Workspace, addressSlug?: string) {
  const navigate = vi.fn()
  renderWithQuery(
    <WorkspaceCard workspace={workspace} addressSlug={addressSlug} onNavigate={navigate} />
  )
  return { navigate }
}

const save = () => fireEvent.click(screen.getByRole("button", { name: "Save" }))
const type = (label: RegExp, value: string) =>
  fireEvent.change(screen.getByLabelText(label), { target: { value } })

describe("WorkspaceCard", () => {
  it("saves a new name and stays on the page", async () => {
    const update = vi.spyOn(workspaceService, "update").mockResolvedValue(ws("team-a", "Team B"))
    const { navigate } = renderCard(ws("team-a"), "team-a")

    type(/^name/i, " Team B ")
    save()

    await waitFor(() => expect(update).toHaveBeenCalled())
    expect(update.mock.calls[0]).toEqual([
      "id-team-a",
      { name: "Team B", slug: "team-a", description: null },
    ])
    expect(navigate).not.toHaveBeenCalled()
  })

  it("warns that old links stop working and loads the new address after a slug change", async () => {
    vi.spyOn(workspaceService, "update").mockResolvedValue(ws("team-b"))
    const { navigate } = renderCard(ws("team-a"), "team-a")

    type(/^slug/i, "team-b")
    expect(screen.getByText(/\/w\/team-a stop working/)).toBeTruthy()
    save()

    await waitFor(() => expect(navigate).toHaveBeenCalledWith("/w/team-b/settings"))
  })

  it("keeps the default workspace's slug read-only", () => {
    renderCard(ws("default", "Default"))
    expect(screen.getByLabelText(/^slug/i).hasAttribute("readonly")).toBe(true)
    expect(screen.getByText(/default workspace keeps its slug/i)).toBeTruthy()
  })

  it("shows a taken slug on its field", async () => {
    vi.spyOn(workspaceService, "update").mockRejectedValue(
      apiError(409, "WORKSPACE_SLUG_TAKEN", "The slug 'x' is already used by another workspace.")
    )
    renderCard(ws("team-a"), "team-a")

    type(/^slug/i, "taken")
    save()

    expect(await screen.findByText(/already used by another workspace/)).toBeTruthy()
    expect(screen.getByLabelText(/^slug/i).getAttribute("aria-invalid")).toBe("true")
  })
})
