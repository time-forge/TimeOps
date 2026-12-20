import { fireEvent, screen, waitFor } from "@testing-library/react"
import { afterEach, describe, expect, it, vi } from "vitest"

import type { Workspace } from "@/@types/models"
import { WorkspaceDeleteCard } from "@/components/settings/workspace-delete-card"
import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import { workspaceService } from "@/services/api/workspace-service"
import { renderWithQuery } from "@/test/render"

afterEach(() => vi.restoreAllMocks())

const ws = (slug: string, name: string) =>
  ({ id: `id-${slug}`, name, slug, description: null, role: "admin" }) as unknown as Workspace

function renderCard(workspace: Workspace, systemAdmin: boolean) {
  const navigate = vi.fn()
  const view = renderWithQuery(<WorkspaceDeleteCard workspace={workspace} onNavigate={navigate} />)
  view.queryClient.setQueryData(AUTH_QUERY_KEYS.UseGetMe(), {
    id: "me",
    email: "me@example.com",
    roles: systemAdmin ? ["system admin"] : [],
  })
  return { navigate, ...view }
}

describe("WorkspaceDeleteCard", () => {
  it("is not shown to people who are not system admins", async () => {
    const { container } = renderCard(ws("team-a", "Team A"), false)
    await waitFor(() => expect(container.textContent).toBe(""))
  })

  it("offers no delete for the default workspace", async () => {
    renderCard(ws("default", "Default"), true)
    expect(await screen.findByText(/default workspace cannot be deleted/i)).toBeTruthy()
    expect(screen.queryByRole("button", { name: /delete workspace/i })).toBeNull()
  })

  it("deletes after the name is typed, then opens the default workspace", async () => {
    const remove = vi.spyOn(workspaceService, "remove").mockResolvedValue(undefined)
    const { navigate } = renderCard(ws("team-a", "Team A"), true)

    fireEvent.click(await screen.findByRole("button", { name: "Delete workspace" }))
    const confirm = await screen.findByRole("button", { name: "Delete" })
    expect(confirm.hasAttribute("disabled")).toBe(true)
    fireEvent.change(screen.getByLabelText("Type Team A to confirm"), {
      target: { value: "Team A" },
    })
    fireEvent.click(confirm)

    await waitFor(() => expect(remove).toHaveBeenCalledWith("id-team-a"))
    await waitFor(() => expect(navigate).toHaveBeenCalledWith("/"))
  })
})
