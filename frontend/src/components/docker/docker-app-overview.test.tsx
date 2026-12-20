import { fireEvent, screen, within } from "@testing-library/react"
import { useState } from "react"
import { beforeAll, beforeEach, expect, it, vi } from "vitest"

import type { DockerApp, DockerContainer, DockerDomainList } from "@/@types/models"
import { DockerAppOverview } from "@/components/docker/docker-app-overview"
import type { ResourceView } from "@/lib/resource-graph"
import { appHealthService } from "@/services/api/app-health-service"
import {
  dockerAppService,
  dockerContainerService,
  dockerDomainService,
  dockerHostContainerService,
} from "@/services/api/docker-service"
import { workspaceService } from "@/services/api/workspace-service"
import { mockReactFlow } from "@/test/react-flow"
import { apiError, renderWithRouter } from "@/test/render"

beforeAll(mockReactFlow)

const web: DockerContainer = {
  service: "web",
  name: "shop-web-1",
  image: "nginx:1.27",
  state: "running",
  health: "healthy",
  status: "Up 2 days (healthy)",
  ports: [{ hostIp: "0.0.0.0", hostPort: 8080, containerPort: 80, protocol: "tcp" }],
  networks: ["shop_default"],
  id: "abc",
  imageId: "sha256:0123456789abcdef0123456789abcdef",
  restartCount: 1,
  startedAt: "2026-12-18T08:00:00Z",
  mounts: [
    { type: "volume", name: "shop_data", source: null, destination: "/data", readOnly: false },
  ],
}

const db: DockerContainer = {
  service: "db",
  name: "shop-db-1",
  image: "postgres:17",
  state: "exited",
  health: "",
  status: "Exited (1) 3 minutes ago",
  ports: [],
  networks: ["shop_default"],
  exitCode: 1,
  restartCount: 4,
  finishedAt: "2026-12-20T07:57:00Z",
}

const webStats = (cpu = 2.14, memory = 190_840_832, limit: number | null = 1_073_741_824) => ({
  containers: [
    {
      container: "shop-web-1",
      cpuPercent: cpu,
      memoryUsedBytes: memory,
      memoryLimitBytes: limit,
      readAt: "2026-12-20T08:00:00Z",
    },
  ],
})

const app = (containers: DockerContainer[]) =>
  ({
    id: "app-1",
    name: "shop",
    dockerHostId: "host-1",
    deployed: true,
    revision: 8,
    lastAppliedAt: "2026-12-18T08:00:00Z",
    containers,
    containersAt: "2026-12-20T07:58:00Z",
    needsApply: false,
    lastRun: null,
  }) as unknown as DockerApp

const props = (containers: DockerContainer[], view: ResourceView = "graph") => ({
  workspaceId: "ws-1",
  app: app(containers),
  refreshing: false,
  view,
  onViewChange: vi.fn(),
  onRefresh: vi.fn(),
})

beforeEach(() => {
  vi.restoreAllMocks()
  vi.spyOn(dockerDomainService, "getList").mockResolvedValue({
    domains: [
      {
        id: "d1",
        service: "web",
        hostname: "shop.example.com",
        path: "/",
        port: 80,
        routeStatus: "active",
        certStatus: "issued",
        certRenewalOverdue: false,
      },
    ],
    services: ["web"],
  } as unknown as DockerDomainList)
  vi.spyOn(appHealthService, "getList").mockResolvedValue([])
  vi.spyOn(workspaceService, "getList").mockResolvedValue([
    { id: "ws-1", slug: "default", name: "Default" },
  ] as never)
  vi.spyOn(dockerHostContainerService, "get").mockRejectedValue(
    apiError(502, "DOCKER_HOST_UNREACHABLE")
  )
  vi.spyOn(dockerContainerService, "getLogs").mockResolvedValue({
    text: "hello from web\n",
    truncated: false,
  } as never)
})

/** A card of the topology, by its accessible name ("Container shop-web-1"). */
const card = (name: string) =>
  screen.getByLabelText(name, { selector: "[role=button],[role=group]" })
const findCard = (name: string) =>
  screen.findByLabelText(name, { selector: "[role=button],[role=group]" })
const isDimmed = (name: string) => card(name).parentElement?.className.includes("opacity-35")

it("shows the topology of the application, with its total CPU on the application's card", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue(webStats())
  renderWithRouter(<DockerAppOverview {...props([web, db])} />)

  expect(await findCard("Container shop-web-1")).toBeTruthy()
  expect(await within(card("Application shop")).findByText("CPU 2.1%")).toBeTruthy()
  // Short, so CPU and memory fit next to it on the card; the words are in the tooltip.
  expect(within(card("Service web")).getByText("1/1").title).toBe("1 of 1 containers running")
  for (const name of [
    "Application shop",
    "Service web",
    "Container shop-db-1",
    "Network shop_default",
    "Volume shop_data",
  ])
    expect(card(name)).toBeTruthy()
  expect(await findCard("Domain shop.example.com")).toBeTruthy()
})

it("shows a running container's CPU and memory on its card, and a stopped one's exit code", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue(webStats())
  renderWithRouter(<DockerAppOverview {...props([web, db])} />)

  const webCard = await findCard("Container shop-web-1")
  expect(await within(webCard).findByText("CPU 2.1%")).toBeTruthy()
  expect(within(webCard).getByText("RAM 182.0 MB")).toBeTruthy()
  const dbCard = card("Container shop-db-1")
  expect(within(dbCard).getByText("exit 1")).toBeTruthy()
  expect(within(dbCard).queryByText(/^CPU/)).toBeNull()
})

it("asks no stats when nothing runs", async () => {
  const getStats = vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  renderWithRouter(<DockerAppOverview {...props([db])} />)

  expect(await findCard("Container shop-db-1")).toBeTruthy()
  expect(within(card("Application shop")).queryByText(/^CPU/)).toBeNull()
  expect(getStats).not.toHaveBeenCalled()
})

it("shows 'Stats unavailable' and keeps the graph when stats fail", async () => {
  vi.spyOn(dockerAppService, "getStats").mockRejectedValue(apiError(502, "DOCKER_HOST_UNREACHABLE"))
  renderWithRouter(<DockerAppOverview {...props([web])} />)

  expect(await screen.findByText("Stats unavailable")).toBeTruthy()
  expect(card("Container shop-web-1")).toBeTruthy()
})

it("shows the application's total memory without a summed limit", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue(webStats(1, 1_048_576, 8_589_934_592))
  renderWithRouter(<DockerAppOverview {...props([web])} />)

  expect(await within(await findCard("Application shop")).findByText("RAM 1.0 MB")).toBeTruthy()
})

it("drops the last numbers once nothing runs", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue(webStats(12.3, 1_048_576, null))
  // The same page, same query cache: the app's container stops while Overview is open.
  function Harness() {
    const [containers, setContainers] = useState([web])
    return (
      <>
        <button onClick={() => setContainers([{ ...web, state: "exited", exitCode: 0 }])}>
          container stops
        </button>
        <DockerAppOverview {...props(containers)} />
      </>
    )
  }
  renderWithRouter(<Harness />)
  expect((await screen.findAllByText("CPU 12.3%")).length).toBeGreaterThan(0)

  fireEvent.click(screen.getByRole("button", { name: "container stops" }))

  expect(await within(card("Container shop-web-1")).findByText("exit 0")).toBeTruthy()
  expect(screen.queryByText("CPU 12.3%")).toBeNull()
})

it("reads the containers again on Refresh", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  const p = props([web])
  renderWithRouter(<DockerAppOverview {...p} />)

  fireEvent.click(await screen.findByRole("button", { name: "Refresh" }))

  expect(p.onRefresh).toHaveBeenCalledOnce()
})

it("asks the page to switch to the tree view", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  const p = props([web])
  renderWithRouter(<DockerAppOverview {...p} />)

  fireEvent.click(await screen.findByRole("tab", { name: /Tree view/ }))

  expect(p.onViewChange).toHaveBeenCalledWith("tree")
})

it("shows the same resources nested in the tree view, with Logs and Shell on each container", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  const p = props([web, db], "tree")
  renderWithRouter(<DockerAppOverview {...p} />)

  const tree = await screen.findByRole("tree", { name: "Resources of shop" })
  const webRow = within(tree).getByRole("treeitem", { name: "Container shop-web-1" })
  expect(within(tree).getByRole("treeitem", { name: "Service web" })).toBeTruthy()
  // A network both containers use is listed under each of them.
  expect(within(tree).getAllByRole("treeitem", { name: "Network shop_default" })).toHaveLength(2)
  expect(screen.queryByRole("region", { name: "Topology of shop" })).toBeNull()

  const dbRow = within(tree).getByRole("treeitem", { name: "Container shop-db-1" })
  const shell = within(dbRow).getByRole("button", {
    name: "Shell of shop-db-1",
  }) as HTMLButtonElement
  expect(shell.disabled).toBe(true)

  fireEvent.click(within(webRow).getByRole("button", { name: "Logs of shop-web-1" }))
  expect(await within(await screen.findByRole("dialog")).findByText("hello from web")).toBeTruthy()
})

it("dims what the filter does not match", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  renderWithRouter(<DockerAppOverview {...props([web, db])} />)
  await findCard("Container shop-web-1")

  fireEvent.change(screen.getByRole("searchbox", { name: "Filter resources" }), {
    target: { value: "postgres" },
  })

  expect(isDimmed("Container shop-db-1")).toBe(false)
  expect(isDimmed("Container shop-web-1")).toBe(true)
})

it("shows — in the details for what an old snapshot does not have", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  const old: DockerContainer = {
    ...web,
    id: undefined,
    imageId: undefined,
    restartCount: undefined,
    startedAt: undefined,
    mounts: undefined,
  }
  renderWithRouter(<DockerAppOverview {...props([old])} />)

  fireEvent.click(await findCard("Container shop-web-1"))

  const sheet = await screen.findByRole("dialog")
  expect(within(sheet).getByText("Restarts").nextElementSibling?.textContent).toBe("—")
  expect(within(sheet).getByText("Mounts").nextElementSibling?.textContent).toBe("—")
})

it("has no start, stop or restart control", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  renderWithRouter(<DockerAppOverview {...props([web, db])} />)

  expect(await findCard("Container shop-web-1")).toBeTruthy()
  expect(screen.queryByRole("button", { name: /^(start|stop|restart)/i })).toBeNull()
})

it("opens the panel from every card but the application's, and goes from a service to its container", async () => {
  vi.spyOn(dockerAppService, "getStats").mockResolvedValue({ containers: [] })
  renderWithRouter(<DockerAppOverview {...props([web, db])} />)

  await findCard("Domain shop.example.com")
  expect(card("Application shop").getAttribute("role")).toBe("group")
  for (const name of ["Volume shop_data", "Network shop_default", "Domain shop.example.com"])
    expect(card(name).getAttribute("role")).toBe("button")

  fireEvent.click(card("Service web"))
  const sheet = await screen.findByRole("dialog", { name: "web" })
  fireEvent.click(within(sheet).getByRole("button", { name: "shop-web-1" }))

  expect(await screen.findByRole("dialog", { name: "shop-web-1" })).toBeTruthy()
})
