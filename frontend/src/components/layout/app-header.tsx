import { Link } from "@tanstack/react-router"
import { Search } from "lucide-react"

import { ContextSwitcher } from "@/components/layout/context-switcher"
import { NamespaceSelect } from "@/components/layout/namespace-select"
import { ThemeToggle } from "@/components/layout/theme-toggle"
import { UserMenu } from "@/components/layout/user-menu"
import { Button } from "@/components/ui/button"
import { Kbd } from "@/components/ui/kbd"
import { SidebarTrigger } from "@/components/ui/sidebar"
import { useClusterContext } from "@/hooks/use-cluster-context"
import { MOCKED_RESOURCES, useMocks } from "@/lib/env"
import { useUiStore } from "@/store/ui"

export function AppHeader() {
  const clusterId = useClusterContext()
  const setCommandOpen = useUiStore((s) => s.setCommandOpen)

  return (
    <header
      data-slot="app-header"
      className="sticky top-0 z-50 flex h-(--header-height) w-full items-center gap-2 border-b bg-background/80 px-3"
    >
      <SidebarTrigger className="md:hidden" />
      <Link to="/" className="mr-2 flex items-center gap-2 font-semibold tracking-tight">
        <span className="flex size-7 items-center justify-center rounded-md bg-primary text-xs font-bold text-primary-foreground">
          T
        </span>
        <span className="hidden sm:inline">TimeOps</span>
      </Link>

      <ContextSwitcher />
      {clusterId && <NamespaceSelect clusterId={clusterId} />}

      <Button
        variant="outline"
        size="sm"
        className="mx-auto hidden w-full max-w-md justify-start gap-2 text-muted-foreground md:flex"
        onClick={() => setCommandOpen(true)}
      >
        <Search />
        <span className="flex-1 text-left">Search pages and clusters…</span>
        <Kbd>⌘K</Kbd>
      </Button>

      <div className="ml-auto flex items-center gap-2 md:ml-0">
        <DataSourceBadge />
        <ThemeToggle />
        <UserMenu />
      </div>
    </header>
  )
}

/** Tells the user whether they are looking at mock data or the Api. */
function DataSourceBadge() {
  return useMocks ? (
    <span className="flex items-center gap-1.5 rounded-md border border-warning/30 bg-warning/10 px-2 py-1 font-mono text-[11px] text-warning">
      <span className="size-1.5 rounded-full bg-warning" /> Mock: {MOCKED_RESOURCES.join(", ")}
    </span>
  ) : (
    <span className="flex items-center gap-1.5 rounded-md border border-success/30 bg-success/10 px-2 py-1 font-mono text-[11px] text-success">
      <span className="size-1.5 animate-pulse rounded-full bg-success" /> Live
    </span>
  )
}
