import { QueryClient, QueryClientProvider } from "@tanstack/react-query"
import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  RouterProvider,
} from "@tanstack/react-router"
import { fireEvent, render, screen } from "@testing-library/react"
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest"

import type { RuntimeMode, SystemInfo, Workspace } from "@/@types/models"
import { AppSidebar } from "@/components/layout/app-sidebar"
import { SidebarProvider } from "@/components/ui/sidebar"
import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import { NAVIGATION_SETTINGS_QUERY_KEYS } from "@/hooks/api/use-navigation-settings"
import { SYSTEM_QUERY_KEYS } from "@/hooks/api/use-system"
import { WORKSPACE_LIST_QUERY_KEY } from "@/hooks/use-workspace-id"

// The sidebar asks for the screen width (use-mobile.ts); jsdom has no matchMedia.
beforeEach(() =>
  vi.stubGlobal("matchMedia", () => ({
    matches: false,
    addEventListener: () => {},
    removeEventListener: () => {},
  }))
)
afterEach(() => {
  vi.unstubAllGlobals()
  localStorage.clear()
})

const WORKSPACE = { id: "ws-1", name: "Default", slug: "default" } as unknown as Workspace

const RELEASE: SystemInfo = {
  version: { number: "0.1.0-dev.5", commit: "dbd632b464b3089ee9c58277667e55f3a3386978" },
}

function renderSidebar(path: string, mode: RuntimeMode = "docker", system: SystemInfo = RELEASE) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  queryClient.setQueryData(AUTH_QUERY_KEYS.UseGetMe(), {
    id: "me",
    email: "me@example.com",
    roles: ["system admin"],
  })
  queryClient.setQueryData(WORKSPACE_LIST_QUERY_KEY, [WORKSPACE])
  queryClient.setQueryData(NAVIGATION_SETTINGS_QUERY_KEYS.UseGetNavigationSettings(WORKSPACE.id), {
    runtimeMode: mode,
  })
  queryClient.setQueryData(SYSTEM_QUERY_KEYS.UseGetSystemInfo(), system)
  const root = createRootRoute()
  const any = createRoute({ getParentRoute: () => root, path: "$", component: Shell })
  const home = createRoute({ getParentRoute: () => root, path: "/", component: Shell })
  const router = createRouter({
    routeTree: root.addChildren([home, any]),
    history: createMemoryHistory({ initialEntries: [path] }),
  })
  return render(
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router as never} />
    </QueryClientProvider>
  )
}

function Shell() {
  return (
    <SidebarProvider>
      <AppSidebar />
    </SidebarProvider>
  )
}

const link = (name: string) => screen.queryByRole("link", { name })

describe("AppSidebar", () => {
  it("shows the daily sections open and Configuration folded", async () => {
    renderSidebar("/")
    expect(await screen.findByRole("link", { name: "Servers" })).toBeTruthy()
    expect(link("Domains")).toBeTruthy()
    expect(link("Variables")).toBeNull()
    const fold = screen.getByRole("button", { name: "Configuration" })
    expect(fold.getAttribute("aria-expanded")).toBe("false")
    // A parent menu item like the pages (same size, an icon), not a small section label.
    expect(fold.getAttribute("data-slot")).toBe("sidebar-menu-button")
    // Its icon, then the chevron.
    expect(fold.querySelectorAll("svg")).toHaveLength(2)
  })

  it("opens a folded section on click and remembers it", async () => {
    const first = renderSidebar("/")
    fireEvent.click(await screen.findByRole("button", { name: "Configuration" }))
    expect(await screen.findByRole("link", { name: "Variables" })).toBeTruthy()
    first.unmount()

    renderSidebar("/")
    expect(await screen.findByRole("link", { name: "Variables" })).toBeTruthy()
  })

  it("lists Variable groups as a page of Configuration", async () => {
    renderSidebar("/variable-groups")
    const page = await screen.findByRole("link", { name: "Variable groups" })
    expect(page.getAttribute("href")).toBe("/variable-groups")
    expect(page.getAttribute("data-active")).not.toBeNull()
  })

  it("opens the folded section that holds the current page", async () => {
    renderSidebar("/variables")
    const page = await screen.findByRole("link", { name: "Variables" })
    expect(page.getAttribute("data-active")).not.toBeNull()
  })

  it("leaves the other runtime out, whatever is folded", async () => {
    renderSidebar("/", "kubernetes")
    expect(await screen.findByRole("link", { name: "Clusters" })).toBeTruthy()
    expect(link("Hosts")).toBeNull()
    expect(link("Domains")).toBeTruthy()
  })

  it("lists Settings in the menu after the folded sections, not at the bottom", async () => {
    renderSidebar("/")
    const settings = await screen.findByRole("link", { name: "Settings" })
    expect(settings.closest("[data-slot=sidebar-footer]")).toBeNull()
    const group = settings.closest("[data-slot=sidebar-group]")
    const items = [...(group?.querySelectorAll("[data-slot=sidebar-menu-button]") ?? [])]
    expect(items.map((item) => item.textContent)).toEqual([
      "Configuration",
      "Administration",
      "Settings",
    ])
  })

  it("lists no planned module", async () => {
    renderSidebar("/", "all")
    await screen.findByRole("link", { name: "Servers" })
    expect(screen.queryByText("Soon")).toBeNull()
  })

  it("shows the running version at the bottom, linked to its release", async () => {
    renderSidebar("/")
    const version = await screen.findByRole("link", { name: "v0.1.0-dev.5" })
    expect(version.getAttribute("href")).toBe(
      "https://github.com/time-forge/TimeOps/releases/tag/v0.1.0-dev.5"
    )
    expect(version.getAttribute("target")).toBe("_blank")
    expect(version.getAttribute("rel")).toBe("noreferrer")
    expect(version.getAttribute("title")).toBe("Commit dbd632b464b3089ee9c58277667e55f3a3386978")
    expect(version.closest("[data-slot=sidebar-footer]")).toBeTruthy()
  })

  it("shows a build outside a release as dev with its commit, without a link", async () => {
    renderSidebar("/", "docker", { version: { number: "0.0.0-dev", commit: "abc1234def" } })
    expect(await screen.findByText("dev · abc1234")).toBeTruthy()
    expect(screen.queryByRole("link", { name: /dev/ })).toBeNull()
  })

  it("shows the version inside a cluster's menu too", async () => {
    renderSidebar("/clusters/c-1")
    expect(await screen.findByRole("link", { name: "v0.1.0-dev.5" })).toBeTruthy()
  })
})
