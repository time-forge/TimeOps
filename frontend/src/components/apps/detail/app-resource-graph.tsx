import { useEffect, useMemo, useRef, useState } from "react"
import {
  Background,
  type Edge,
  type NodeChange,
  ReactFlow,
  ReactFlowProvider,
  useKeyPress,
  useReactFlow,
  useViewport,
} from "@xyflow/react"
import "@xyflow/react/dist/style.css"

import type { AppHealth, AppResourceNode } from "@/@types/models"
import {
  NODE_HEIGHT,
  NODE_WIDTH,
  type ResourceCardNode,
  ResourceNodeCard,
} from "@/components/apps/detail/resource-node-card"
import { type NodeAction, nodeActions } from "@/components/apps/detail/use-node-actions"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import {
  APP_NODE_ID,
  childrenByParent,
  compareNodes,
  hiddenByCollapse,
  matchesSearch,
  nodeId,
} from "@/lib/app-tree"
import { cn } from "@/lib/utils"
import { useThemeStore } from "@/store/theme"

const nodeTypes = { resource: ResourceNodeCard }
/** ELK (~1.5 MB) loads with the first graph, not with the page bundle; one instance for every layout. */
let elkInstance: Promise<import("elkjs/lib/elk-api").ELK> | null = null
const loadElk = () =>
  (elkInstance ??= import("elkjs/lib/elk.bundled.js").then(({ default: ELK }) => new ELK()))
const LAYOUT_OPTIONS = {
  "elk.algorithm": "layered",
  "elk.direction": "RIGHT",
  "elk.spacing.nodeNode": "45",
  "elk.layered.spacing.nodeNodeBetweenLayers": "100",
  "elk.padding": "[top=40,left=40,bottom=40,right=40]",
  // Children keep the order they are given in (workloads first), like Argo CD's tree.
  "elk.layered.considerModelOrder.strategy": "NODES_AND_EDGES",
}
const FIT = { padding: 0.15, duration: 300 }
const MIN_ZOOM = 0.2
const MAX_ZOOM = 2.5
/** Zoom per wheel pixel with Ctrl held (one mouse notch, ~100 px, zooms ~15 %), like Cmd + wheel. */
const CTRL_WHEEL_ZOOM = 0.002
const LINE_WHEEL_ZOOM = 0.05
const EDGE_STYLE = { stroke: "var(--muted-foreground)", strokeWidth: 1.5, strokeDasharray: "4 4" }

type Positions = Map<string, { x: number; y: number }>

const TIER_GAP_X = 100
const TIER_GAP_Y = 45

/** Fallback layout (the reference's tiered layout): one column per depth from the application, cards stacked. */
function tieredLayout(ids: string[], edges: { source: string; target: string }[]): Positions {
  const depth = new Map<string, number>([[ids[0], 0]])
  for (let changed = true; changed;) {
    changed = false
    for (const e of edges) {
      const d = depth.get(e.source)
      if (d !== undefined && (depth.get(e.target) ?? -1) < d + 1) {
        depth.set(e.target, d + 1)
        changed = true
      }
    }
  }
  const rows = new Map<number, number>()
  const result: Positions = new Map()
  for (const id of ids) {
    const d = depth.get(id) ?? 1
    const row = rows.get(d) ?? 0
    rows.set(d, row + 1)
    result.set(id, { x: d * (NODE_WIDTH + TIER_GAP_X), y: row * (NODE_HEIGHT + TIER_GAP_Y) })
  }
  return result
}

// The layout key: node ids, then edge ids ("source->target"); none of them contains these separators.
const LIST_SEPARATOR = "|"
const SHAPE_SEPARATOR = "#"
const EDGE_ARROW = "->"
const edgeId = (source: string, target: string) => `${source}${EDGE_ARROW}${target}`
const ends = (id: string) => {
  const [source, target] = id.split(EDGE_ARROW)
  return { source, target }
}

type Props = {
  app: { name: string; health: AppHealth; synced: boolean | null; createdAt: string }
  nodes: AppResourceNode[]
  search: string
  selectedId: string | null
  onOpen: (node: AppResourceNode | null) => void
  onAction: (action: NodeAction, node: AppResourceNode) => void
}

/** The application's objects as a left-to-right graph (reference: FlowCanvas, Argo CD's application view). */
export function AppResourceGraph(props: Props) {
  return (
    <ReactFlowProvider>
      <Canvas {...props} />
    </ReactFlowProvider>
  )
}

function Canvas({ app, nodes, search, selectedId, onOpen, onAction }: Props) {
  const theme = useThemeStore((s) => s.theme)
  const { fitView, zoomIn, zoomOut, getViewport, setViewport } = useReactFlow()
  const frame = useRef<HTMLDivElement>(null)
  const ctrlHeld = useKeyPress("Control")
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const [positions, setPositions] = useState<Positions>(new Map())
  const [layoutRun, setLayoutRun] = useState(0)
  // The view fits the graph after the first layout and on "Auto layout", not when a poll adds or removes a pod.
  const laidOut = useRef(false)
  const fittedRun = useRef(0)

  const byId = useMemo(() => new Map(nodes.map((n) => [nodeId(n), n])), [nodes])
  const children = useMemo(() => {
    const map = childrenByParent(nodes)
    for (const [parent, ids] of map)
      map.set(
        parent,
        [...ids].sort((a, b) => compareNodes(byId.get(a)!, byId.get(b)!))
      )
    return map
  }, [nodes, byId])
  const hidden = useMemo(() => hiddenByCollapse(children, collapsed), [children, collapsed])

  // Edges follow the tree: application → its objects → their children (hidden ones dropped).
  const edges = useMemo<Edge[]>(() => {
    const result: Edge[] = []
    for (const [parent, ids] of children)
      for (const id of ids)
        if (!hidden.has(id) && !hidden.has(parent))
          result.push({
            id: edgeId(parent, id),
            source: parent,
            target: id,
            type: "smoothstep",
            style: EDGE_STYLE,
          })
    return result
  }, [children, hidden])

  // The layout only changes with the graph's shape, not with every poll (health, ages).
  const shape = useMemo(
    () =>
      [APP_NODE_ID, ...nodes.map(nodeId).filter((id) => !hidden.has(id))].join(LIST_SEPARATOR) +
      SHAPE_SEPARATOR +
      edges.map((e) => e.id).join(LIST_SEPARATOR),
    [nodes, hidden, edges]
  )
  useEffect(() => {
    let cancelled = false
    const [idPart, edgePart] = shape.split(SHAPE_SEPARATOR)
    const layoutEdges = edgePart
      ? edgePart.split(LIST_SEPARATOR).map((id) => ({ id, ...ends(id) }))
      : []
    loadElk()
      .then((elk) =>
        elk.layout({
          id: "root",
          layoutOptions: LAYOUT_OPTIONS,
          children: idPart
            .split(LIST_SEPARATOR)
            .map((id) => ({ id, width: NODE_WIDTH, height: NODE_HEIGHT })),
          edges: layoutEdges.map((e) => ({ id: e.id, sources: [e.source], targets: [e.target] })),
        })
      )
      .then((graph) => {
        if (cancelled) return
        setPositions(
          new Map((graph.children ?? []).map((c) => [c.id, { x: c.x ?? 0, y: c.y ?? 0 }]))
        )
        if (!laidOut.current || fittedRun.current !== layoutRun)
          requestAnimationFrame(() => void fitView(FIT))
        laidOut.current = true
        fittedRun.current = layoutRun
      })
      // ELK failed (or did not load): columns by depth, so the graph stays readable.
      .catch(
        () => !cancelled && setPositions(tieredLayout(idPart.split(LIST_SEPARATOR), layoutEdges))
      )
    return () => {
      cancelled = true
    }
  }, [shape, layoutRun, fitView])

  // Dragging moves a card; the next layout (shape change or "Auto layout") places it again.
  const onNodesChange = (changes: NodeChange<ResourceCardNode>[]) => {
    const moved = changes.filter((c) => c.type === "position" && c.position)
    if (moved.length === 0) return
    setPositions((current) => {
      const next = new Map(current)
      for (const change of moved)
        if (change.type === "position" && change.position) next.set(change.id, change.position)
      return next
    })
  }

  // Ctrl + wheel zooms around the pointer. React Flow treats every Ctrl + wheel as a trackpad pinch and scales it
  // ten times on macOS, so one mouse notch jumped to the zoom limit. Only while the key is really held: a pinch
  // (also ctrlKey, no key down) keeps React Flow's handling.
  useEffect(() => {
    const el = frame.current
    if (!el || !ctrlHeld) return
    const onWheel = (e: WheelEvent) => {
      e.preventDefault()
      e.stopPropagation()
      const { x, y, zoom } = getViewport()
      const step = e.deltaMode === WheelEvent.DOM_DELTA_LINE ? LINE_WHEEL_ZOOM : CTRL_WHEEL_ZOOM
      const next = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, zoom * 2 ** (-e.deltaY * step)))
      const rect = el.getBoundingClientRect()
      const px = e.clientX - rect.left
      const py = e.clientY - rect.top
      void setViewport({
        x: px - ((px - x) * next) / zoom,
        y: py - ((py - y) * next) / zoom,
        zoom: next,
      })
    }
    el.addEventListener("wheel", onWheel, { capture: true, passive: false })
    return () => el.removeEventListener("wheel", onWheel, { capture: true })
  }, [ctrlHeld, getViewport, setViewport])

  const toggle = (id: string) =>
    setCollapsed((current) => {
      const next = new Set(current)
      if (!next.delete(id)) next.add(id)
      return next
    })

  const flowNodes = useMemo<ResourceCardNode[]>(() => {
    const card = (id: string, resource: AppResourceNode | null): ResourceCardNode => ({
      id,
      type: "resource",
      position: positions.get(id) ?? { x: 0, y: 0 },
      // Fixed size: React Flow never has to measure a card again after a poll rebuilds the node objects.
      width: NODE_WIDTH,
      height: NODE_HEIGHT,
      selected: id === selectedId,
      draggable: true,
      data: {
        resource,
        app: resource ? undefined : app,
        childCount: children.get(id)?.length ?? 0,
        collapsed: collapsed.has(id),
        dimmed: Boolean(search.trim()) && (resource ? !matchesSearch(resource, search) : true),
        actions: resource ? nodeActions(resource) : [],
        onOpen: () => onOpen(resource),
        onToggle: () => toggle(id),
        onAction: (action) => resource && onAction(action, resource),
      },
    })
    return [
      card(APP_NODE_ID, null),
      ...nodes.filter((n) => !hidden.has(nodeId(n))).map((n) => card(nodeId(n), n)),
    ]
  }, [app, nodes, hidden, positions, selectedId, children, collapsed, search, onOpen, onAction])

  return (
    // React Flow needs a definite height: a percentage of a min-height parent resolves to auto (0 px), so the flow
    // fills an absolute layer of the card, which grows with the page column.
    <div className="relative min-h-155 w-full flex-1 overflow-hidden rounded-xl border">
      {/* Floating canvas toolbar (reference: Auto layout, zoom in / out, zoom % = fit). */}
      <div className="absolute top-4 left-6 z-20 flex items-center rounded-xl border bg-popover/95 p-1 text-popover-foreground shadow-lg backdrop-blur-md select-none">
        <ToolbarButton
          label="Auto layout (ELK)"
          onClick={() => setLayoutRun((n) => n + 1)}
          className="gap-1.5 font-semibold text-primary"
        >
          <Icon name="autoLayout" className="size-3.5" />
          <span className="hidden font-mono text-[11px] sm:inline">Auto layout</span>
        </ToolbarButton>
        <div className="mx-1.5 h-4 w-px bg-border" />
        <ToolbarButton label="Zoom in" onClick={() => void zoomIn({ duration: 200 })}>
          <Icon name="zoomIn" className="size-3.5" />
        </ToolbarButton>
        <ToolbarButton label="Zoom out" onClick={() => void zoomOut({ duration: 200 })}>
          <Icon name="zoomOut" className="size-3.5" />
        </ToolbarButton>
        <ZoomPercent onFit={() => void fitView(FIT)} />
      </div>

      <div ref={frame} className="absolute inset-0">
        <ReactFlow
          nodes={flowNodes}
          edges={edges}
          nodeTypes={nodeTypes}
          onNodesChange={onNodesChange}
          fitView
          colorMode={theme}
          minZoom={MIN_ZOOM}
          maxZoom={MAX_ZOOM}
          panOnScroll
          nodesConnectable={false}
          nodesFocusable={false}
          edgesFocusable={false}
          proOptions={{ hideAttribution: true }}
          className="bg-muted/30!"
        >
          <Background gap={20} size={1.2} color="var(--border)" />
        </ReactFlow>
      </div>
    </div>
  )
}

/** The zoom % (fits the view on click); its own component, so only it re-renders while panning or zooming. */
function ZoomPercent({ onFit }: { onFit: () => void }) {
  const { zoom } = useViewport()
  return (
    <ToolbarButton
      label="Fit to view"
      onClick={onFit}
      className="px-2 font-mono text-[11px] font-bold text-primary"
    >
      {Math.round(zoom * 100)}%
    </ToolbarButton>
  )
}

function ToolbarButton({
  label,
  onClick,
  className,
  children,
}: {
  label: string
  onClick: () => void
  className?: string
  children: React.ReactNode
}) {
  return (
    <Button
      variant="ghost"
      size="sm"
      aria-label={label}
      title={label}
      onClick={onClick}
      className={cn("px-1.5", className)}
    >
      {children}
    </Button>
  )
}
