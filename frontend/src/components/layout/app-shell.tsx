import { AppHeader } from "@/components/layout/app-header"
import { AppSidebar } from "@/components/layout/app-sidebar"
import { CommandMenu } from "@/components/layout/command-menu"
import { SidebarInset, SidebarProvider } from "@/components/ui/sidebar"

/**
 * Sidebar the full height on the left (logo, workspace, context, menu); on the right the header (search, theme,
 * account) above the page (docs/ui.md "Layout").
 */
export function AppShell({ children }: { children: React.ReactNode }) {
  return (
    <div className="[--header-height:--spacing(14)]">
      <SidebarProvider>
        <AppSidebar />
        <SidebarInset className="h-svh min-w-0 bg-transparent">
          <AppHeader />
          <div className="flex-1 overflow-y-auto">{children}</div>
        </SidebarInset>
        <CommandMenu />
      </SidebarProvider>
    </div>
  )
}
