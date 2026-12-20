import { Search } from "lucide-react"

import { ThemeToggle } from "@/components/layout/theme-toggle"
import { UserMenu } from "@/components/layout/user-menu"
import { Button } from "@/components/ui/button"
import { Kbd } from "@/components/ui/kbd"
import { SidebarTrigger } from "@/components/ui/sidebar"
import { useUiStore } from "@/store/ui"

/** Above the page, right of the sidebar: search on the left, theme and account on the right. */
export function AppHeader() {
  const setCommandOpen = useUiStore((s) => s.setCommandOpen)

  return (
    <header
      data-slot="app-header"
      className="sticky top-0 z-50 flex h-(--header-height) w-full shrink-0 items-center gap-2 border-b bg-background/80 px-3"
    >
      <SidebarTrigger className="md:hidden" />

      <Button
        variant="outline"
        size="sm"
        className="hidden w-full max-w-md justify-start gap-2 text-muted-foreground md:flex"
        onClick={() => setCommandOpen(true)}
      >
        <Search />
        <span className="flex-1 text-left">Search pages, apps and servers…</span>
        <Kbd>⌘K</Kbd>
      </Button>

      <div className="ml-auto flex items-center gap-2">
        <ThemeToggle />
        <UserMenu />
      </div>
    </header>
  )
}
