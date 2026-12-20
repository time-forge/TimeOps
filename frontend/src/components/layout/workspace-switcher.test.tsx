import { fireEvent, screen, waitFor } from "@testing-library/react"
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest"

import type { Workspace } from "@/@types/models"
import { WorkspaceSwitcher } from "@/components/layout/workspace-switcher"
import { SidebarProvider } from "@/components/ui/sidebar"
import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import { WORKSPACE_LIST_QUERY_KEY } from "@/hooks/use-workspace-id"
import { workspaceService } from "@/services/api/workspace-service"
import { renderWithQuery } from "@/test/render"

// The sidebar asks for the screen width (use-mobile.ts); jsdom has no matchMedia.
beforeEach(() =>
  vi.stubGlobal("matchMedia", () => ({
    matches: false,
    addEventListener: () => {},
    removeEventListener: () => {},
  }))
)
afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

const ws = (slug: string, name: string) =>
  ({ id: `id-${slug}`, name, slug, role: "admin" }) as unknown as Workspace

function renderSwitcher(systemAdmin: boolean) {
  const navigate = vi.fn()
  const view = renderWithQuery(
    <SidebarProvider>
      <WorkspaceSwitcher onNavigate={navigate} />
    </SidebarProvider>
  )
  view.queryClient.setQueryData(AUTH_QUERY_KEYS.UseGetMe(), {
    id: "me",
    email: "me@example.com",
    roles: systemAdmin ? ["system admin"] : [],
  })
  view.queryClient.setQueryData(WORKSPACE_LIST_QUERY_KEY, [
    ws("default", "Default"),
    ws("team-a", "Team A"),
  ])
  return { navigate }
}

// The page has no slug in its address in tests: the default workspace is the current one.
const openMenu = async () =>
  fireEvent.click(await screen.findByRole("button", { name: /workspace: default/i }))

describe("WorkspaceSwitcher", () => {
  it("lists the user's workspaces with the current one checked", async () => {
    renderSwitcher(false)
    await openMenu()

    const current = await screen.findByRole("menuitemradio", { name: /default/i })
    const other = screen.getByRole("menuitemradio", { name: /team a/i })
    expect(current.getAttribute("aria-checked")).toBe("true")
    expect(other.getAttribute("aria-checked")).toBe("false")
  })

  it("loads the other workspace's Overview when picked", async () => {
    const { navigate } = renderSwitcher(false)
    await openMenu()

    fireEvent.click(await screen.findByRole("menuitemradio", { name: /team a/i }))

    await waitFor(() => expect(navigate).toHaveBeenCalledWith("/w/team-a/"))
  })

  it("offers Create workspace only to a system admin", async () => {
    renderSwitcher(false)
    await openMenu()
    await screen.findByRole("menuitemradio", { name: /team a/i })
    expect(screen.queryByRole("menuitem", { name: /create workspace/i })).toBeNull()
  })

  it("goes to the new workspace once a system admin created it", async () => {
    vi.spyOn(workspaceService, "create").mockResolvedValue(ws("team-b", "Team B"))
    const { navigate } = renderSwitcher(true)
    await openMenu()

    fireEvent.click(await screen.findByRole("menuitem", { name: /create workspace/i }))
    fireEvent.change(await screen.findByLabelText(/^name/i), { target: { value: "Team B" } })
    fireEvent.click(screen.getByRole("button", { name: "Create workspace" }))

    await waitFor(() => expect(navigate).toHaveBeenCalledWith("/w/team-b/"))
  })
})
