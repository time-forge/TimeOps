// The shape of a resource graph, free of any runtime (Kubernetes, Docker): who is whose child, what a collapse hides,
// and a column layout for when ELK cannot run. Used by components/shared/resource-graph.

export type GraphItem = { id: string; parentIds: string[] }

/** The two views of an application's resources: Topology (graph) and Tree view. */
export const RESOURCE_VIEWS = ["graph", "tree"] as const
export type ResourceView = (typeof RESOURCE_VIEWS)[number]

/** How the graph canvas fits its nodes into view. */
export const FIT_VIEW = { padding: 0.15, duration: 300 }

export type Position = { x: number; y: number }

/** Child ids by parent id, in the order the items are given; a parent missing from the graph is ignored. */
export function childrenByParent(items: GraphItem[]): Map<string, string[]> {
  const ids = new Set(items.map((i) => i.id))
  const result = new Map<string, string[]>()
  for (const item of items)
    for (const parent of item.parentIds)
      if (ids.has(parent)) result.set(parent, [...(result.get(parent) ?? []), item.id])
  return result
}

/** Nodes with no parent in the graph. */
export function rootIds(items: GraphItem[]): string[] {
  const ids = new Set(items.map((i) => i.id))
  return items.filter((i) => !i.parentIds.some((p) => ids.has(p))).map((i) => i.id)
}

/**
 * The nodes shown: the roots, then the children of every shown node that is not collapsed. A node with several
 * parents stays while one of them shows it.
 */
export function visibleIds(items: GraphItem[], collapsed: Set<string>): Set<string> {
  const children = childrenByParent(items)
  const visible = new Set<string>()
  const queue = rootIds(items)
  while (queue.length > 0) {
    const id = queue.shift()!
    if (visible.has(id)) continue
    visible.add(id)
    if (!collapsed.has(id)) queue.push(...(children.get(id) ?? []))
  }
  return visible
}

export type TierSize = { width: number; height: number; gapX: number; gapY: number }

/** Fallback layout: one column per depth from the first node, a column's nodes stacked in the given order. */
export function tieredLayout(
  ids: string[],
  edges: { source: string; target: string }[],
  size: TierSize
): Map<string, Position> {
  const depth = new Map<string, number>(ids.length > 0 ? [[ids[0], 0]] : [])
  for (let changed = true; changed;) {
    changed = false
    for (const e of edges) {
      const d = depth.get(e.source)
      if (d !== undefined && (depth.get(e.target) ?? -1) < d + 1 && d + 1 < ids.length) {
        depth.set(e.target, d + 1)
        changed = true
      }
    }
  }
  const rows = new Map<number, number>()
  const result = new Map<string, Position>()
  for (const id of ids) {
    const d = depth.get(id) ?? 1
    const row = rows.get(d) ?? 0
    rows.set(d, row + 1)
    result.set(id, { x: d * (size.width + size.gapX), y: row * (size.height + size.gapY) })
  }
  return result
}
