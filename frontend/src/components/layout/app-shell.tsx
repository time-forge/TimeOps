import { AppHeader } from "@/components/layout/app-header"
import { AppSidebar } from "@/components/layout/app-sidebar"
import { BottomDock } from "@/components/layout/bottom-dock"
import { CommandMenu } from "@/components/layout/command-menu"
import { SidebarInset, SidebarProvider } from "@/components/ui/sidebar"

/** Header across the top, context sidebar on the left, page + bottom dock on the right (docs/ui.md "Layout"). */
export function AppShell({ children }: { children: React.ReactNode }) {
  return (
    <div className="[--header-height:--spacing(14)]">
      <SidebarProvider className="flex flex-col">
        <AppHeader />
        <div className="flex flex-1">
          <AppSidebar />
          <SidebarInset className="h-[calc(100svh-var(--header-height))] min-w-0">
            <div className="flex-1 overflow-y-auto">{children}</div>
            <BottomDock />
          </SidebarInset>
        </div>
        <CommandMenu />
      </SidebarProvider>
    </div>
  )
}
