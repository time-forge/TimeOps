import { useEffect, useMemo, useRef, useState } from "react"
import {
  Background,
  type Edge,
  Handle,
  type Node,
  type NodeChange,
  type NodeProps,
  Position,
  ReactFlow,
  ReactFlowProvider,
  useKeyPress,
  useReactFlow,
} from "@xyflow/react"
import "@xyflow/react/dist/style.css"

import { ResourceGraphToolbar } from "@/components/shared/resource-graph/resource-graph-toolbar"
import {
  childrenByParent,
  FIT_VIEW,
  type GraphItem,
  type Position as Point,
  tieredLayout,
  visibleIds,
} from "@/lib/resource-graph"
import { useThemeStore } from "@/store/theme"

/** What a card needs from the canvas; spread it into ResourceNodeShell. */
export type GraphCardContext = {
  childCount: number
  collapsed: boolean
  onToggle: () => void
  selected: boolean
  dimmed: boolean
}

type CardData = { content: React.ReactNode }
type CardNode = Node<CardData, "card">

/** The canvas's one node type: the runtime's card between invisible handles (edges run left to right). */
function CardNodeView({ data }: NodeProps<CardNode>) {
  return (
    <>
      <Handle type="target" position={Position.Left} className="opacity-0" />
      {data.content}
      <Handle type="source" position={Position.Right} className="opacity-0" />
    </>
  )
}

const nodeTypes = { card: CardNodeView }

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
  // Children keep the order they are given in.
  "elk.layered.considerModelOrder.strategy": "NODES_AND_EDGES",
}
const GAP_X = 100
const GAP_Y = 45
const MIN_ZOOM = 0.2
const MAX_ZOOM = 2.5
/** Zoom per wheel pixel with Ctrl held (one mouse notch, ~100 px, zooms ~15 %), like Cmd + wheel. */
const CTRL_WHEEL_ZOOM = 0.002
const LINE_WHEEL_ZOOM = 0.05
const EDGE_STYLE = { stroke: "var(--muted-foreground)", strokeWidth: 1.5, strokeDasharray: "4 4" }

// The layout key: node ids, then edge ids ("source->target"); ids never contain these separators' combination.
const LIST_SEPARATOR = "|"
const SHAPE_SEPARATOR = "#"
const EDGE_ARROW = "->"
const edgeId = (source: string, target: string) => `${source}${EDGE_ARROW}${target}`
const ends = (id: string) => {
  const [source, target] = id.split(EDGE_ARROW)
  return { source, target }
}

type Props<T extends GraphItem> = {
  /** Roots have no parent; a node may have several parents. Order = the order children are laid out in. */
  items: T[]
  nodeSize: { width: number; height: number }
  /** The canvas's accessible name. */
  label: string
  renderCard: (item: T, context: GraphCardContext) => React.ReactNode
  selectedId?: string | null
  isDimmed?: (item: T) => boolean
}

/**
 * A resource graph, left to right, laid out by ELK (columns by depth when ELK fails), with collapse, drag, zoom and the
 * floating toolbar. Free of any runtime: the caller gives the items and draws each card.
 */
export function ResourceGraphCanvas<T extends GraphItem>(props: Props<T>) {
  return (
    <ReactFlowProvider>
      <Canvas {...props} />
    </ReactFlowProvider>
  )
}

function Canvas<T extends GraphItem>({
  items,
  nodeSize,
  label,
  renderCard,
  selectedId = null,
  isDimmed,
}: Props<T>) {
  const theme = useThemeStore((s) => s.theme)
  const { fitView, getViewport, setViewport } = useReactFlow()
  const frame = useRef<HTMLDivElement>(null)
  const ctrlHeld = useKeyPress("Control")
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const [positions, setPositions] = useState<Map<string, Point>>(new Map())
  const [layoutRun, setLayoutRun] = useState(0)
  // The view fits after the first layout and on "Auto layout", not when a poll changes a value.
  const laidOut = useRef(false)
  const fittedRun = useRef(0)

  const children = useMemo(() => childrenByParent(items), [items])
  const visible = useMemo(() => visibleIds(items, collapsed), [items, collapsed])

  const edges = useMemo<Edge[]>(() => {
    const result: Edge[] = []
    for (const [parent, ids] of children)
      for (const id of ids)
        if (visible.has(parent) && visible.has(id) && !collapsed.has(parent))
          result.push({
            id: edgeId(parent, id),
            source: parent,
            target: id,
            type: "smoothstep",
            style: EDGE_STYLE,
          })
    return result
  }, [children, visible, collapsed])

  // The layout changes only with the graph's shape, never with a value inside a card.
  const shape = useMemo(
    () =>
      items
        .filter((i) => visible.has(i.id))
        .map((i) => i.id)
        .join(LIST_SEPARATOR) +
      SHAPE_SEPARATOR +
      edges.map((e) => e.id).join(LIST_SEPARATOR),
    [items, visible, edges]
  )
  useEffect(() => {
    let cancelled = false
    const [idPart, edgePart] = shape.split(SHAPE_SEPARATOR)
    const ids = idPart ? idPart.split(LIST_SEPARATOR) : []
    const layoutEdges = edgePart
      ? edgePart.split(LIST_SEPARATOR).map((id) => ({ id, ...ends(id) }))
      : []
    loadElk()
      .then((elk) =>
        elk.layout({
          id: "root",
          layoutOptions: LAYOUT_OPTIONS,
          children: ids.map((id) => ({ id, width: nodeSize.width, height: nodeSize.height })),
          edges: layoutEdges.map((e) => ({ id: e.id, sources: [e.source], targets: [e.target] })),
        })
      )
      .then((graph) => {
        if (cancelled) return
        setPositions(
          new Map((graph.children ?? []).map((c) => [c.id, { x: c.x ?? 0, y: c.y ?? 0 }]))
        )
        if (!laidOut.current || fittedRun.current !== layoutRun)
          requestAnimationFrame(() => void fitView(FIT_VIEW))
        laidOut.current = true
        fittedRun.current = layoutRun
      })
      // ELK failed (or did not load): columns by depth, so the graph stays readable.
      .catch(
        () =>
          !cancelled &&
          setPositions(tieredLayout(ids, layoutEdges, { ...nodeSize, gapX: GAP_X, gapY: GAP_Y }))
      )
    return () => {
      cancelled = true
    }
  }, [shape, layoutRun, fitView, nodeSize])

  // Dragging moves a card; the next layout (shape change or "Auto layout") places it again.
  const onNodesChange = (changes: NodeChange<CardNode>[]) => {
    const moved = changes.filter((c) => c.type === "position" && c.position)
    if (moved.length === 0) return
    setPositions((current) => {
      const next = new Map(current)
      for (const change of moved)
        if (change.type === "position" && change.position) next.set(change.id, change.position)
      return next
    })
  }

  // Ctrl + wheel zooms around the pointer. React Flow treats every Ctrl + wheel as a trackpad pinch and scales it ten
  // times on macOS, so one mouse notch jumped to the zoom limit. Only while the key is really held: a pinch (also
  // ctrlKey, no key down) keeps React Flow's handling.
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

  const flowNodes = useMemo<CardNode[]>(() => {
    const toggle = (id: string) =>
      setCollapsed((current) => {
        const next = new Set(current)
        if (!next.delete(id)) next.add(id)
        return next
      })
    return items
      .filter((item) => visible.has(item.id))
      .map((item) => ({
        id: item.id,
        type: "card" as const,
        position: positions.get(item.id) ?? { x: 0, y: 0 },
        // Fixed size: React Flow never has to measure a card again after a poll rebuilds the node objects.
        width: nodeSize.width,
        height: nodeSize.height,
        selected: item.id === selectedId,
        draggable: true,
        data: {
          content: renderCard(item, {
            childCount: children.get(item.id)?.length ?? 0,
            collapsed: collapsed.has(item.id),
            onToggle: () => toggle(item.id),
            selected: item.id === selectedId,
            dimmed: isDimmed?.(item) ?? false,
          }),
        },
      }))
  }, [items, visible, positions, nodeSize, selectedId, renderCard, children, collapsed, isDimmed])

  return (
    // React Flow needs a definite height: the flow fills an absolute layer of a box with a minimum height.
    <section
      aria-label={label}
      className="relative min-h-80 w-full flex-1 overflow-hidden rounded-lg border"
    >
      <ResourceGraphToolbar onAutoLayout={() => setLayoutRun((n) => n + 1)} />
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
    </section>
  )
}
