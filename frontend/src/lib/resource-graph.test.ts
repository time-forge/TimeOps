import { describe, expect, it } from "vitest"

import { childrenByParent, rootIds, tieredLayout, visibleIds } from "@/lib/resource-graph"

// root → a → a1, root → b; shared has two parents (a and b).
const items = [
  { id: "root", parentIds: [] },
  { id: "a", parentIds: ["root"] },
  { id: "b", parentIds: ["root"] },
  { id: "a1", parentIds: ["a"] },
  { id: "shared", parentIds: ["a", "b"] },
]

describe("childrenByParent", () => {
  it("lists every child under each of its parents, in the given order", () => {
    const children = childrenByParent(items)

    expect(children.get("root")).toEqual(["a", "b"])
    expect(children.get("a")).toEqual(["a1", "shared"])
    expect(children.get("b")).toEqual(["shared"])
  })

  it("ignores a parent that is not in the graph", () => {
    const children = childrenByParent([{ id: "x", parentIds: ["gone"] }])

    expect(children.size).toBe(0)
  })
})

describe("rootIds", () => {
  it("is every node without a parent in the graph", () => {
    expect(rootIds([...items, { id: "orphan", parentIds: ["gone"] }])).toEqual(["root", "orphan"])
  })
})

describe("visibleIds", () => {
  it("shows everything when nothing is collapsed", () => {
    expect(visibleIds(items, new Set())).toEqual(new Set(items.map((i) => i.id)))
  })

  it("hides the descendants of a collapsed node", () => {
    const visible = visibleIds(items, new Set(["root"]))

    expect([...visible]).toEqual(["root"])
  })

  it("keeps a node with two parents while one of them is open", () => {
    const visible = visibleIds(items, new Set(["a"]))

    expect(visible.has("a1")).toBe(false)
    expect(visible.has("shared")).toBe(true)
  })

  it("hides a node with two parents once both are collapsed", () => {
    expect(visibleIds(items, new Set(["a", "b"])).has("shared")).toBe(false)
  })
})

describe("tieredLayout", () => {
  it("puts each node one column further than its parent, stacking a column's nodes", () => {
    const edges = [
      { source: "root", target: "a" },
      { source: "root", target: "b" },
      { source: "a", target: "a1" },
    ]
    const size = { width: 100, height: 50, gapX: 10, gapY: 5 }

    const positions = tieredLayout(["root", "a", "b", "a1"], edges, size)

    expect(positions.get("root")).toEqual({ x: 0, y: 0 })
    expect(positions.get("a")).toEqual({ x: 110, y: 0 })
    expect(positions.get("b")).toEqual({ x: 110, y: 55 })
    expect(positions.get("a1")).toEqual({ x: 220, y: 0 })
  })
})
