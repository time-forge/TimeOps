import { QueryClient, QueryClientProvider } from "@tanstack/react-query"
import {
  createMemoryHistory,
  createRootRoute,
  createRouter,
  RouterProvider,
} from "@tanstack/react-router"
import { fireEvent, render, screen, waitFor } from "@testing-library/react"
import { beforeAll, beforeEach, expect, it, vi } from "vitest"

import type { DockerApp } from "@/@types/models"
import { Route } from "@/routes/_app/docker-apps/$appId"
import { appHealthService } from "@/services/api/app-health-service"
import {
  dockerAppRunService,
  dockerAppService,
  dockerDomainService,
  dockerTemplateService,
} from "@/services/api/docker-service"
import { variableGroupService } from "@/services/api/variable-group-service"
import { secretService } from "@/services/api/secret-service"
import { workspaceService } from "@/services/api/workspace-service"
import { mockReactFlow } from "@/test/react-flow"

beforeAll(mockReactFlow)

const PAGE_PATH = "/docker-apps/$appId"

/** The page alone at `path`, keeping its `$appId` parameter (test/render's renderRoute uses the path itself as the route). */
function renderPage(path: string) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const root = createRootRoute()
  const page = Route.update({ id: PAGE_PATH, path: PAGE_PATH, getParentRoute: () => root } as never)
  const router = createRouter({
    routeTree: root.addChildren([page]),
    history: createMemoryHistory({ initialEntries: [path] }),
  })
  render(
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router as never} />
    </QueryClientProvider>
  )
  return { router }
}

const app = {
  id: "app-1",
  name: "shop",
  composeProject: "shop-x1",
  dockerHostId: "host-1",
  dockerHostName: "docker-1",
  compose: "services:\n  web:\n    image: nginx\n",
  composeUnreadable: false,
  timeoutSeconds: 300,
  deployed: true,
  revision: 1,
  lastAppliedAt: "2026-12-20T08:00:00Z",
  lastRunId: null,
  containers: [
    {
      service: "web",
      name: "shop-x1-web-1",
      image: "nginx",
      state: "running",
      health: "",
      status: "Up",
      ports: [],
      networks: [],
    },
  ],
  containersAt: "2026-12-20T08:00:00Z",
  createdAt: "2026-12-20T07:00:00Z",
  createdBy: "me",
  updatedAt: null,
  variableGroupIds: [],
  secretRefs: [],
  template: null,
  templateVersion: null,
  inputs: {},
  templateSecrets: {},
  connection: null,
  lastRun: null,
  needsApply: false,
  limits: {},
  environment: null,
} as unknown as DockerApp

beforeEach(() => {
  vi.restoreAllMocks()
  vi.spyOn(workspaceService, "getList").mockResolvedValue([
    { id: "ws-1", slug: "default", name: "Default" },
  ] as never)
  vi.spyOn(dockerAppService, "getById").mockResolvedValue(app)
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  vi.spyOn(dockerAppRunService, "getList").mockResolvedValue({
    items: [],
    page: 1,
    pageSize: 10,
    totalCount: 0,
  } as never)
  vi.spyOn(dockerTemplateService, "getList").mockResolvedValue([] as never)
  vi.spyOn(dockerDomainService, "getList").mockResolvedValue({ domains: [], services: [] } as never)
  vi.spyOn(secretService, "getList").mockResolvedValue([] as never)
  vi.spyOn(variableGroupService, "getList").mockResolvedValue([] as never)
  vi.spyOn(appHealthService, "getList").mockResolvedValue([])
})

it("opens the Overview's Topology by default", async () => {
  renderPage("/docker-apps/app-1")

  expect(await screen.findByRole("region", { name: "Topology of shop" })).toBeTruthy()
  expect(screen.queryByRole("tree")).toBeNull()
})

it("opens the Tree view from ?view=tree", async () => {
  renderPage("/docker-apps/app-1?view=tree")

  expect(await screen.findByRole("tree", { name: "Resources of shop" })).toBeTruthy()
  expect(screen.queryByRole("region", { name: "Topology of shop" })).toBeNull()
})

it("keeps the chosen view in the address", async () => {
  const { router } = renderPage("/docker-apps/app-1")

  fireEvent.click(await screen.findByRole("tab", { name: /Tree view/ }))

  await waitFor(() => expect(router.state.location.search).toMatchObject({ view: "tree" }))
  expect(await screen.findByRole("tree", { name: "Resources of shop" })).toBeTruthy()
})

it("ignores an unknown view", async () => {
  renderPage("/docker-apps/app-1?view=nonsense")

  expect(await screen.findByRole("region", { name: "Topology of shop" })).toBeTruthy()
})
