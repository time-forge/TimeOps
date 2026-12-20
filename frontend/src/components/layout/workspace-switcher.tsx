import { ChevronsUpDown } from "lucide-react"
import { useState } from "react"

import { Icon } from "@/components/shared/icons"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem } from "@/components/ui/sidebar"
import { CreateWorkspaceDialog } from "@/components/workspaces/create-workspace-dialog"
import { isSystemAdmin, useGetMe } from "@/hooks/api/use-auth"
import { useGetWorkspaceList, useWorkspaceId } from "@/hooks/use-workspace-id"
import { loadPage, workspaceHomeHref } from "@/lib/workspace-url"

/**
 * The workspace the pages work in, at the very top of the sidebar; another one loads its Overview (`/w/{slug}/`), and system
 * admins create one here (docs/superpowers/specs/2026-12-20-workspace-url-design.md).
 */
export function WorkspaceSwitcher({
  onNavigate = loadPage,
}: {
  onNavigate?: (href: string) => void
}) {
  const { data: workspaces = [] } = useGetWorkspaceList()
  const currentId = useWorkspaceId()
  const systemAdmin = isSystemAdmin(useGetMe().data)
  const [creating, setCreating] = useState(false)
  const current = workspaces.find((w) => w.id === currentId)
  const goTo = (slug: string) => onNavigate(workspaceHomeHref(slug))

  return (
    <SidebarMenu>
      <SidebarMenuItem>
        <DropdownMenu>
          <DropdownMenuTrigger
            render={
              <SidebarMenuButton
                size="lg"
                aria-label={`Workspace: ${current?.name ?? "none"}`}
                className="py-1.5 pl-0 data-popup-open:bg-sidebar-accent"
              />
            }
          >
            {/* No left padding: the logo's edge lines up with the edge of the menu items below. */}
            <img src="/logo.svg" alt="" className="size-9 shrink-0" />
            <span className="grid flex-1 gap-0.5 text-left leading-tight">
              <span className="truncate text-base font-semibold">
                {current?.name ?? "Workspace"}
              </span>
              {/* What this control is; the user's role is in the account menu. */}
              <span className="truncate text-xs text-muted-foreground">Workspace</span>
            </span>
            <ChevronsUpDown className="ml-auto opacity-60" />
          </DropdownMenuTrigger>
          <DropdownMenuContent className="w-(--anchor-width) min-w-56" align="start">
            <DropdownMenuGroup>
              <DropdownMenuLabel>Workspaces</DropdownMenuLabel>
              <DropdownMenuRadioGroup
                value={currentId ?? ""}
                onValueChange={(id: string) => {
                  const picked = workspaces.find((w) => w.id === id)
                  if (picked && picked.id !== currentId) goTo(picked.slug)
                }}
              >
                {workspaces.map((w) => (
                  <DropdownMenuRadioItem key={w.id} value={w.id}>
                    <span className="truncate">{w.name}</span>
                    <span className="ml-2 truncate text-xs text-muted-foreground">{w.slug}</span>
                  </DropdownMenuRadioItem>
                ))}
              </DropdownMenuRadioGroup>
            </DropdownMenuGroup>
            {systemAdmin && (
              <>
                <DropdownMenuSeparator />
                <DropdownMenuItem onClick={() => setCreating(true)}>
                  <Icon name="add" />
                  Create workspace
                </DropdownMenuItem>
              </>
            )}
          </DropdownMenuContent>
        </DropdownMenu>
      </SidebarMenuItem>
      {creating && (
        <CreateWorkspaceDialog
          onClose={() => setCreating(false)}
          onCreated={(workspace) => goTo(workspace.slug)}
        />
      )}
    </SidebarMenu>
  )
}
