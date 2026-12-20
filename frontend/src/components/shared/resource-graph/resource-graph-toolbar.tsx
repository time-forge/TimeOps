import { useReactFlow, useViewport } from "@xyflow/react"

import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { FIT_VIEW } from "@/lib/resource-graph"
import { cn } from "@/lib/utils"

const ZOOM_STEP = { duration: 200 }

/** The canvas's floating tools: Auto layout, zoom in / out, zoom % (fits the view). Inside a ReactFlowProvider. */
export function ResourceGraphToolbar({ onAutoLayout }: { onAutoLayout: () => void }) {
  const { zoomIn, zoomOut, fitView } = useReactFlow()
  return (
    <div className="absolute top-4 left-6 z-20 flex items-center rounded-lg border bg-popover/95 p-1 text-popover-foreground shadow-lg backdrop-blur-md select-none">
      <ToolbarButton
        label="Auto layout"
        onClick={onAutoLayout}
        className="gap-1.5 font-semibold text-primary"
      >
        <Icon name="autoLayout" className="size-3.5" />
        <span className="hidden font-mono text-xs sm:inline">Auto layout</span>
      </ToolbarButton>
      <div className="mx-1.5 h-4 w-px bg-border" />
      <ToolbarButton label="Zoom in" onClick={() => void zoomIn(ZOOM_STEP)}>
        <Icon name="zoomIn" className="size-3.5" />
      </ToolbarButton>
      <ToolbarButton label="Zoom out" onClick={() => void zoomOut(ZOOM_STEP)}>
        <Icon name="zoomOut" className="size-3.5" />
      </ToolbarButton>
      <ZoomPercent onFit={() => void fitView(FIT_VIEW)} />
    </div>
  )
}

/** Its own component, so only it re-renders while panning or zooming. */
function ZoomPercent({ onFit }: { onFit: () => void }) {
  const { zoom } = useViewport()
  return (
    <ToolbarButton
      label="Fit to view"
      onClick={onFit}
      className="px-2 font-mono text-xs font-bold text-primary"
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
