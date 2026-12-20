import { describe, expect, it } from "vitest"

import type { DockerContainer, DockerContainerStats, DockerDomain } from "@/@types/models"
import {
  APP_ID,
  buildDockerGraph,
  containerHealth,
  matchesSearch,
  sumStats,
  worstHealth,
} from "@/lib/docker-app-graph"

const container = (over: Partial<DockerContainer>): DockerContainer => ({
  service: "web",
  name: "shop-web-1",
  image: "nginx:1.27",
  state: "running",
  health: "",
  status: "Up",
  ports: [],
  networks: ["shop_default"],
  ...over,
})

const web = container({
  mounts: [
    { type: "volume", name: "shop_data", source: null, destination: "/data", readOnly: false },
    { type: "bind", name: "conf", source: "/srv/conf", destination: "/conf", readOnly: true },
  ],
})
const db = container({
  service: "db",
  name: "shop-db-1",
  image: "postgres:17",
  mounts: [
    { type: "volume", name: "shop_data", source: null, destination: "/var/lib", readOnly: false },
  ],
})
const domain = (over: Partial<DockerDomain>) =>
  ({
    id: "d1",
    hostname: "shop.example.com",
    path: "/",
    service: "web",
    port: 80,
    routeStatus: "active",
    certStatus: "issued",
    certRenewalOverdue: false,
    ...over,
  }) as DockerDomain
const stats = (name: string, cpu: number, memory: number): DockerContainerStats => ({
  container: name,
  cpuPercent: cpu,
  memoryUsedBytes: memory,
  memoryLimitBytes: null,
  readAt: "2026-12-20T08:00:00Z",
})

const byId = (nodes: ReturnType<typeof buildDockerGraph>) => new Map(nodes.map((n) => [n.id, n]))

describe("buildDockerGraph", () => {
  it("hangs services under the application and containers under their service", () => {
    const nodes = byId(buildDockerGraph("shop", [web, db], [], []))

    expect(nodes.get(APP_ID)?.parentIds).toEqual([])
    expect(nodes.get("service:web")?.parentIds).toEqual([APP_ID])
    expect(nodes.get("container:shop-web-1")?.parentIds).toEqual(["service:web"])
    expect(nodes.get("container:shop-db-1")?.parentIds).toEqual(["service:db"])
  })

  it("links a shared network and a shared named volume to every container using it; bind mounts are no node", () => {
    const nodes = byId(buildDockerGraph("shop", [web, db], [], []))

    expect(nodes.get("network:shop_default")?.parentIds).toEqual([
      "container:shop-db-1",
      "container:shop-web-1",
    ])
    expect(nodes.get("volume:shop_data")?.parentIds).toEqual([
      "container:shop-db-1",
      "container:shop-web-1",
    ])
    expect(nodes.has("volume:conf")).toBe(false)
  })

  it("links a volume mounted twice by one container once", () => {
    const twice = container({
      mounts: [
        { type: "volume", name: "shop_data", source: null, destination: "/a", readOnly: false },
        { type: "volume", name: "shop_data", source: null, destination: "/b", readOnly: true },
      ],
    })

    const nodes = byId(buildDockerGraph("shop", [twice], [], []))

    expect(nodes.get("volume:shop_data")?.parentIds).toEqual(["container:shop-web-1"])
  })

  it("hangs a domain under the service it routes to, and keeps one of a service with no container under the app", () => {
    const nodes = byId(
      buildDockerGraph("shop", [web], [domain({}), domain({ id: "d2", service: "api" })], [])
    )

    expect(nodes.get("domain:d1")?.parentIds).toEqual(["service:web"])
    expect(nodes.get("domain:d2")?.parentIds).toEqual([APP_ID])
  })

  it("orders services, then the containers of each, by name", () => {
    const nodes = buildDockerGraph("shop", [web, db], [], [])

    expect(nodes.filter((n) => n.kind === "service").map((n) => n.name)).toEqual(["db", "web"])
  })

  it("gives a container the stats of its name, and a service and the application their sum", () => {
    const nodes = byId(
      buildDockerGraph(
        "shop",
        [web, db],
        [],
        [stats("shop-web-1", 1.5, 100), stats("shop-db-1", 2, 50)]
      )
    )

    expect(nodes.get("container:shop-web-1")?.usage).toEqual({
      cpuPercent: 1.5,
      memoryUsedBytes: 100,
    })
    expect(nodes.get("service:web")?.usage).toEqual({ cpuPercent: 1.5, memoryUsedBytes: 100 })
    expect(nodes.get(APP_ID)?.usage).toEqual({ cpuPercent: 3.5, memoryUsedBytes: 150 })
  })

  it("ignores stats of a container that no longer runs", () => {
    const stopped = container({ state: "exited", exitCode: 0 })

    const nodes = byId(buildDockerGraph("shop", [stopped], [], [stats("shop-web-1", 9, 9)]))

    expect(nodes.get("container:shop-web-1")?.usage).toBeNull()
    expect(nodes.get(APP_ID)?.usage).toBeNull()
  })

  it("counts running containers of a service", () => {
    const second = container({ name: "shop-web-2", state: "exited", exitCode: 1 })

    const nodes = byId(buildDockerGraph("shop", [web, second], [], []))

    expect(nodes.get("service:web")?.running).toEqual({ running: 1, total: 2 })
  })

  it("gives the service and the application the worst health of their containers", () => {
    const failing = container({ service: "db", name: "shop-db-1", state: "exited", exitCode: 1 })

    const nodes = byId(buildDockerGraph("shop", [web, failing], [], []))

    expect(nodes.get("service:web")?.health).toBe("healthy")
    expect(nodes.get("service:db")?.health).toBe("degraded")
    expect(nodes.get(APP_ID)?.health).toBe("degraded")
  })

  it("is only the application when no container was seen", () => {
    expect(buildDockerGraph("shop", [], [], []).map((n) => n.id)).toEqual([APP_ID])
  })
})

describe("containerHealth", () => {
  it.each([
    [{ state: "running", health: "" }, "healthy"],
    [{ state: "running", health: "healthy" }, "healthy"],
    [{ state: "running", health: "unhealthy" }, "degraded"],
    [{ state: "running", health: "starting" }, "progressing"],
    [{ state: "restarting", health: "" }, "progressing"],
    [{ state: "created", health: "" }, "progressing"],
    [{ state: "paused", health: "" }, "suspended"],
    [{ state: "exited", health: "", exitCode: 0 }, "suspended"],
    [{ state: "exited", health: "", exitCode: 137 }, "degraded"],
    [{ state: "exited", health: "" }, "degraded"],
    [{ state: "dead", health: "" }, "degraded"],
    [{ state: "something-new", health: "" }, "unknown"],
  ] as const)("%o → %s", (over, expected) => {
    expect(containerHealth(container(over))).toBe(expected)
  })
})

describe("domain health", () => {
  it.each([
    [{}, "healthy"],
    [{ routeStatus: "pending" }, "progressing"],
    [{ routeStatus: "waiting_proxy" }, "progressing"],
    [{ routeStatus: "failed" }, "degraded"],
    [{ certStatus: "failed" }, "degraded"],
    [{ certRenewalOverdue: true }, "degraded"],
    [{ routeStatus: "inactive" }, "suspended"],
  ] as const)("%o → %s", (over, expected) => {
    const nodes = byId(buildDockerGraph("shop", [web], [domain(over as Partial<DockerDomain>)], []))

    expect(nodes.get("domain:d1")?.health).toBe(expected)
  })
})

describe("worstHealth", () => {
  it("prefers degraded over everything, and is unknown for nothing", () => {
    expect(worstHealth(["healthy", "progressing", "degraded"])).toBe("degraded")
    expect(worstHealth(["healthy", "suspended"])).toBe("suspended")
    expect(worstHealth([])).toBe("unknown")
  })
})

describe("matchesSearch", () => {
  const nodes = byId(buildDockerGraph("shop", [web], [domain({})], []))

  it("matches the name, the kind and a container's image, ignoring case", () => {
    expect(matchesSearch(nodes.get("container:shop-web-1")!, "WEB-1")).toBe(true)
    expect(matchesSearch(nodes.get("container:shop-web-1")!, "nginx")).toBe(true)
    expect(matchesSearch(nodes.get("volume:shop_data")!, "volume")).toBe(true)
    expect(matchesSearch(nodes.get("domain:d1")!, "example.com")).toBe(true)
  })

  it("matches everything for an empty search and nothing unrelated", () => {
    expect(matchesSearch(nodes.get("service:web")!, "  ")).toBe(true)
    expect(matchesSearch(nodes.get("service:web")!, "postgres")).toBe(false)
  })
})

describe("sumStats", () => {
  it("adds CPU and memory and never a limit", () => {
    expect(sumStats([stats("a", 1, 10), stats("b", 2, 20)])).toEqual({
      cpuPercent: 3,
      memoryUsedBytes: 30,
    })
  })
})
