import { fireEvent, screen, waitFor, within } from "@testing-library/react"
import { useState } from "react"
import { beforeEach, expect, it, vi } from "vitest"

import type { DockerContainer, DockerDomain } from "@/@types/models"
import { DockerResourceSheet } from "@/components/docker/resource/docker-resource-sheet"
import { buildDockerGraph, type ResourceTab } from "@/lib/docker-app-graph"
import {
  dockerContainerService,
  dockerHostContainerService,
  dockerNetworkService,
  dockerVolumeService,
} from "@/services/api/docker-service"
import { workspaceService } from "@/services/api/workspace-service"
import { apiError, renderWithRouter } from "@/test/render"

// The terminal needs a canvas and a SignalR connection: only whether it is opened, and for what, matters here.
vi.mock("@/components/docker/docker-container-shell", () => ({
  DockerContainerShell: ({ container }: { container: string }) => (
    <div>terminal of {container}</div>
  ),
}))

const container = (name: string, over: Partial<DockerContainer> = {}): DockerContainer => ({
  service: "web",
  name,
  image: "nginx:1.27",
  state: "running",
  health: "healthy",
  status: "Up 2 days (healthy)",
  ports: [{ hostIp: "0.0.0.0", hostPort: 8080, containerPort: 80, protocol: "tcp" }],
  networks: ["shop_default"],
  restartCount: 1,
  mounts: [
    { type: "volume", name: "shop_data", source: null, destination: "/data", readOnly: false },
  ],
  ...over,
})

const domain = (over: Partial<DockerDomain> = {}) =>
  ({
    id: "d1",
    service: "web",
    hostname: "shop.example.com",
    path: "/app",
    port: 80,
    https: true,
    redirectToId: null,
    routeStatus: "active",
    routeError: null,
    dnsStatus: "ok",
    dnsAddresses: ["203.0.113.7"],
    certStatus: "issued",
    certNotAfter: null,
    certError: null,
    certHint: null,
    certRenewalOverdue: false,
    warnings: [],
    ...over,
  }) as unknown as DockerDomain

const stats = [
  {
    container: "web-1",
    cpuPercent: 2.14,
    memoryUsedBytes: 1_048_576,
    memoryLimitBytes: null,
    readAt: "2026-12-20T08:00:00Z",
  },
]

const onSelect = vi.fn()
const onClose = vi.fn()

/** The panel open on one node; it moves and closes as the Overview tab makes it. */
function show(
  id: string,
  tab: ResourceTab = "details",
  containers = [container("web-1")],
  domains = [domain()]
) {
  const nodes = buildDockerGraph("shop", containers, domains, stats)
  function Harness() {
    const [selected, setSelected] = useState<{ id: string; tab: ResourceTab } | null>({ id, tab })
    return (
      <DockerResourceSheet
        workspaceId="ws-1"
        dockerHostId="host-1"
        nodes={nodes}
        selected={selected}
        onSelect={(next) => {
          onSelect(next)
          setSelected(next)
        }}
        onClose={() => {
          onClose()
          setSelected(null)
        }}
      />
    )
  }
  return renderWithRouter(<Harness />)
}

const value = (sheet: HTMLElement, label: string) =>
  within(sheet).getByText(label, { selector: "dt" }).nextElementSibling?.textContent

beforeEach(() => {
  vi.restoreAllMocks()
  onSelect.mockReset()
  onClose.mockReset()
  vi.spyOn(workspaceService, "getList").mockResolvedValue([
    { id: "ws-1", slug: "default", name: "Default" },
  ] as never)
  vi.spyOn(dockerHostContainerService, "get").mockResolvedValue({
    restartPolicy: { name: "on-failure", maximumRetryCount: 3 },
    memoryLimitBytes: 1_073_741_824,
    nanoCpus: 500_000_000,
    networks: [{ name: "shop_default", ipAddress: "172.20.0.2", aliases: [] }],
    labels: { "com.docker.compose.project": "shop" },
  } as never)
  vi.spyOn(dockerContainerService, "getLogs").mockImplementation(
    async (_ws, _host, name) => ({ text: `log of ${name}\n`, truncated: false }) as never
  )
})

it("shows a container's snapshot with what the host adds: addresses, policy, limits, labels", async () => {
  show("container:web-1")
  const sheet = await screen.findByRole("dialog", { name: "web-1" })

  expect(value(sheet, "Image")).toBe("nginx:1.27")
  expect(value(sheet, "Ports")).toBe("8080→80")
  expect(value(sheet, "Mounts")).toBe("shop_data → /data")
  expect(value(sheet, "CPU")).toBe("CPU 2.1%")
  await waitFor(() => expect(value(sheet, "Networks")).toBe("shop_default 172.20.0.2"))
  expect(value(sheet, "Restart policy")).toBe("on-failure (max 3)")
  expect(value(sheet, "Memory limit")).toBe("1.0 GB")
  expect(value(sheet, "CPU limit")).toBe("0.5 CPU")
  expect(value(sheet, "Labels")).toContain("com.docker.compose.project=shop")
  // Logs are read only once their tab is open.
  expect(dockerContainerService.getLogs).not.toHaveBeenCalled()
})

it("keeps the snapshot when the host cannot be read", async () => {
  vi.mocked(dockerHostContainerService.get).mockRejectedValue(
    apiError(502, "DOCKER_HOST_UNREACHABLE", "host down")
  )
  show("container:web-1")
  const sheet = await screen.findByRole("dialog")

  expect(await within(sheet).findByText(/host down/)).toBeTruthy()
  expect(value(sheet, "Image")).toBe("nginx:1.27")
  expect(value(sheet, "Networks")).toBe("shop_default")
  expect(value(sheet, "Memory limit")).toBe("—")
})

it("reads a container's log in the panel", async () => {
  show("container:web-1")
  const sheet = await screen.findByRole("dialog")

  fireEvent.click(within(sheet).getByRole("tab", { name: "Logs" }))

  expect(await within(sheet).findByText("log of web-1")).toBeTruthy()
  expect(dockerContainerService.getLogs).toHaveBeenCalledWith(
    "ws-1",
    "host-1",
    "web-1",
    expect.anything()
  )
})

it("opens a shell only on Connect, and Escape then belongs to the terminal", async () => {
  show("container:web-1", "shell")
  const sheet = await screen.findByRole("dialog")
  expect(within(sheet).queryByText("terminal of web-1")).toBeNull()

  fireEvent.click(within(sheet).getByRole("button", { name: "Connect" }))
  const terminal = within(sheet).getByText("terminal of web-1")
  fireEvent.keyDown(terminal, { key: "Escape" })
  expect(onClose).not.toHaveBeenCalled()

  fireEvent.click(within(sheet).getByRole("button", { name: "Disconnect" }))
  expect(within(sheet).queryByText("terminal of web-1")).toBeNull()
  fireEvent.keyDown(sheet, { key: "Escape" })
  expect(onClose).toHaveBeenCalledOnce()
})

it("has no Shell tab for a stopped container, and falls back to its details", async () => {
  show("container:web-1", "shell", [container("web-1", { state: "exited", exitCode: 1 })])
  const sheet = await screen.findByRole("dialog")

  expect(within(sheet).queryByRole("tab", { name: "Shell" })).toBeNull()
  expect(within(sheet).getByRole("tab", { name: "Logs" })).toBeTruthy()
  expect(value(sheet, "Exit code")).toBe("1")
})

it("shows a service's total, containers and domains, and opens a container from it", async () => {
  show("service:web", "details", [container("web-1"), container("web-2", { state: "exited" })])
  const sheet = await screen.findByRole("dialog", { name: "web" })

  expect(value(sheet, "Running")).toBe("1 of 2 containers")
  expect(value(sheet, "CPU")).toBe("CPU 2.1%")
  expect(within(sheet).getByRole("button", { name: "shop.example.com/app" })).toBeTruthy()

  fireEvent.click(within(sheet).getByRole("button", { name: "web-2" }))
  expect(onSelect).toHaveBeenCalledWith({ id: "container:web-2", tab: "details" })
  expect(await screen.findByRole("dialog", { name: "web-2" })).toBeTruthy()
})

it("starts a service's log on a running container, and offers a choice only for several", async () => {
  show("service:web", "logs", [
    container("web-1", { state: "exited", exitCode: 1 }),
    container("web-2"),
  ])
  const sheet = await screen.findByRole("dialog")

  expect(await within(sheet).findByText("log of web-2")).toBeTruthy()
  expect(within(sheet).getByRole("combobox", { name: "Container" })).toBeTruthy()
})

it("offers no container choice for a service with one", async () => {
  show("service:web", "logs")
  const sheet = await screen.findByRole("dialog")

  expect(await within(sheet).findByText("log of web-1")).toBeTruthy()
  expect(within(sheet).queryByRole("combobox", { name: "Container" })).toBeNull()
})

it("shows a domain's link, target, and why its route and certificate fail", async () => {
  show("domain:d1", "details", undefined, [
    domain({
      routeStatus: "failed",
      routeError: "no such port",
      certStatus: "failed",
      certError: "acme: 403",
      certHint: "Open port 80",
    }),
  ])
  const sheet = await screen.findByRole("dialog", { name: "shop.example.com/app" })

  const link = within(sheet).getByRole("link", { name: /https:\/\/shop.example.com\/app/ })
  expect(link.getAttribute("href")).toBe("https://shop.example.com/app")
  expect(link.getAttribute("rel")).toBe("noreferrer")
  expect(value(sheet, "Target")).toBe("web:80")
  for (const text of ["no such port", "acme: 403", "Open port 80"])
    expect(within(sheet).getByText(text)).toBeTruthy()
  expect(within(sheet).queryByRole("tab")).toBeNull()
})

it("names the domain a redirect goes to", async () => {
  show("domain:d1", "details", undefined, [
    domain({ redirectToId: "d2" }),
    domain({ id: "d2", hostname: "www.example.com", path: "/" }),
  ])
  const sheet = await screen.findByRole("dialog")

  expect(value(sheet, "Target")).toBe("redirects to www.example.com")
})

const volume = (sizeBytes: number | null) => ({
  project: null,
  binds: [],
  volumes: [
    {
      name: "shop_data",
      volume: "data",
      driver: "local",
      createdAt: "2026-12-18T08:00:00Z",
      mountpoint: "/var/lib/docker/volumes/shop_data/_data",
      sizeBytes,
      mounts: [{ service: "web", container: "web-1", destination: "/data", readOnly: true }],
      deletable: false,
      managedBy: { kind: "app" },
    },
  ],
})

it("shows a volume, and measures its size only when asked", async () => {
  const getList = vi
    .spyOn(dockerVolumeService, "getList")
    .mockImplementation(async (_ws, _host, _project, sizes) =>
      sizes ? (volume(1_048_576) as never) : (volume(null) as never)
    )
  show("volume:shop_data")
  const sheet = await screen.findByRole("dialog", { name: "shop_data" })

  expect(await within(sheet).findByText("/var/lib/docker/volumes/shop_data/_data")).toBeTruthy()
  expect(value(sheet, "Driver")).toBe("local")
  expect(value(sheet, "Mounted by")).toBe("web-1 → /data (read-only)")
  expect(getList.mock.calls.every(([, , , sizes]) => !sizes)).toBe(true)

  fireEvent.click(within(sheet).getByRole("button", { name: "Measure size" }))
  expect(await within(sheet).findByText("1.0 MB")).toBeTruthy()
})

it("keeps a volume's details when measuring it fails", async () => {
  vi.spyOn(dockerVolumeService, "getList").mockImplementation(
    async (_ws, _host, _project, sizes) => {
      if (sizes) throw apiError(502, "DOCKER_HOST_UNREACHABLE", "host down")
      return volume(null) as never
    }
  )
  show("volume:shop_data")
  const sheet = await screen.findByRole("dialog")

  fireEvent.click(await within(sheet).findByRole("button", { name: "Measure size" }))

  expect(await within(sheet).findByText("host down")).toBeTruthy()
  expect(value(sheet, "Driver")).toBe("local")
})

it("shows a network's subnets and the address of each container", async () => {
  vi.spyOn(dockerNetworkService, "getList").mockResolvedValue({
    addressPools: null,
    items: [
      {
        id: "n1",
        name: "shop_default",
        driver: "bridge",
        scope: "local",
        internal: false,
        createdAt: null,
        subnets: ["172.20.0.0/16"],
        containers: [{ container: "web-1", ipAddress: "172.20.0.2" }],
        managedBy: { kind: "app" },
        unused: false,
        protected: false,
      },
    ],
  } as never)
  show("network:shop_default")
  const sheet = await screen.findByRole("dialog", { name: "shop_default" })

  expect(await within(sheet).findByText("172.20.0.0/16")).toBeTruthy()
  expect(value(sheet, "Internal")).toBe("No")
  expect(value(sheet, "Containers")).toBe("web-1 172.20.0.2")
})

it("says when the host no longer has a network, and why one cannot be read", async () => {
  const getList = vi
    .spyOn(dockerNetworkService, "getList")
    .mockResolvedValue({ addressPools: null, items: [] })
  const first = show("network:shop_default")
  expect(await screen.findByText(/no longer on the Docker host/)).toBeTruthy()
  first.unmount()

  getList.mockRejectedValue(apiError(502, "DOCKER_HOST_UNREACHABLE", "host down"))
  show("network:shop_default")
  expect(await screen.findByText("host down")).toBeTruthy()
})
