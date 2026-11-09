import { ChevronUp, ScrollText, X } from "lucide-react"

import { EmptyState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { useUiStore } from "@/store/ui"

/** Shared bottom tray: run logs now; pod logs, shell and port forwards come with the cluster tools. */
export function BottomDock() {
  const { dockOpen, openDock, closeDock } = useUiStore()

  if (!dockOpen) {
    return (
      <div className="flex h-8 shrink-0 items-center gap-1 border-t bg-sidebar px-2">
        <Button variant="ghost" size="xs" onClick={() => openDock("logs")}>
          <ScrollText />
          Logs
        </Button>
        <ChevronUp className="ml-auto size-3.5 text-muted-foreground" />
      </div>
    )
  }

  return (
    <div className="flex h-72 shrink-0 flex-col border-t bg-sidebar">
      <div className="flex h-8 items-center gap-1 border-b px-2">
        <Button variant="secondary" size="xs">
          <ScrollText />
          Logs
        </Button>
        <Button
          variant="ghost"
          size="icon-xs"
          className="ml-auto"
          aria-label="Close dock"
          onClick={closeDock}
        >
          <X />
        </Button>
      </div>
      <div className="flex-1 overflow-auto p-3">
        <EmptyState
          title="No log stream open"
          description="Open a run from the Runs page to follow its log here."
        />
      </div>
    </div>
  )
}
