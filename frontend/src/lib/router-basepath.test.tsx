import {
  Link,
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  RouterProvider,
} from "@tanstack/react-router"
import { act, render, screen } from "@testing-library/react"
import { describe, expect, it } from "vitest"

import { workspaceBasepath } from "@/lib/workspace-url"

// What router.tsx relies on: the router adds and strips the workspace prefix, so pages and links never see it.
function renderAt(path: string) {
  const root = createRootRoute()
  const page = (p: string) =>
    createRoute({
      getParentRoute: () => root,
      path: p,
      component: () => (
        <div>
          <span>page {p}</span>
          <Link to="/runs">Runs</Link>
        </div>
      ),
    })
  const history = createMemoryHistory({ initialEntries: [path] })
  const router = createRouter({
    routeTree: root.addChildren([page("/servers"), page("/runs")]),
    history,
    basepath: workspaceBasepath("team-a"),
  })
  render(<RouterProvider router={router as never} />)
  return { router, history }
}

describe("router with a workspace basepath", () => {
  it("matches routes without the prefix", async () => {
    const { router } = renderAt("/w/team-a/servers")
    expect(await screen.findByText("page /servers")).toBeTruthy()
    expect(router.state.location.pathname).toBe("/servers")
  })

  it("writes links with the prefix", async () => {
    renderAt("/w/team-a/servers")
    expect((await screen.findByRole("link", { name: "Runs" })).getAttribute("href")).toBe(
      "/w/team-a/runs"
    )
  })

  it("keeps the prefix when navigating to an internal href (sign-in redirect)", async () => {
    const { router, history } = renderAt("/w/team-a/servers")
    await screen.findByText("page /servers")
    const internal = router.state.location.href
    expect(internal).toBe("/servers")
    await act(() => router.navigate({ href: "/runs" }))
    expect(history.location.pathname).toBe("/w/team-a/runs")
  })
})
