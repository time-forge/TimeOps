import { Link, useLocation } from "@tanstack/react-router"
import { ChevronLeft, ChevronRight } from "lucide-react"
import { useState } from "react"

import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarMenu,
  SidebarMenuBadge,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarMenuSub,
} from "@/components/ui/sidebar"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible"
import { AppVersion } from "@/components/layout/app-version"
import { WorkspaceSwitcher } from "@/components/layout/workspace-switcher"
import {
  clusterNav,
  dockerHostNav,
  globalSettingsNav,
  isNavActive,
  visibleGlobalNav,
  type GlobalNavItem,
  type GlobalNavSection,
} from "@/config/navigation"
import { isSystemAdmin, useGetMe } from "@/hooks/api/use-auth"
import { useGetClusterById } from "@/hooks/api/use-cluster"
import { useGetDockerHostList } from "@/hooks/api/use-docker"
import { useRuntimeMode } from "@/hooks/api/use-navigation-settings"
import { useClusterContext } from "@/hooks/use-cluster-context"
import { useDockerHostContext } from "@/hooks/use-docker-host-context"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { readOpenSections, saveSectionOpen } from "@/lib/nav-sections"

export function AppSidebar() {
  const clusterId = useClusterContext()
  const dockerHostId = useDockerHostContext()
  return (
    <Sidebar>
      <SidebarHeader className="p-0">
        {/* As high as the page header, so their bottom borders line up. */}
        <div className="flex h-(--header-height) shrink-0 items-center border-b px-2">
          <WorkspaceSwitcher />
        </div>
      </SidebarHeader>
      {clusterId ? (
        <ClusterSidebarContent clusterId={clusterId} />
      ) : dockerHostId ? (
        <DockerHostSidebarContent hostId={dockerHostId} />
      ) : (
        <GlobalSidebarContent />
      )}
      <SidebarFooter>
        <AppVersion />
      </SidebarFooter>
    </Sidebar>
  )
}

/** A Docker host's own menu (like a cluster's): back to the hosts list, then its pages. */
function DockerHostSidebarContent({ hostId }: { hostId: string }) {
  const { pathname } = useLocation()
  const { data: hosts } = useGetDockerHostList(useWorkspaceId())
  const host = hosts?.find((h) => h.id === hostId)
  const base = `/docker-hosts/${hostId}`

  return (
    <SidebarContent>
      <SidebarGroup>
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton
              render={<Link to="/docker-hosts" />}
              className="text-muted-foreground"
            >
              <ChevronLeft />
              <span>All Docker hosts</span>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarGroup>
      <SidebarGroup>
        <SidebarGroupLabel className="truncate">{host?.name ?? "Docker host"}</SidebarGroupLabel>
        <SidebarGroupContent>
          <SidebarMenu>
            {dockerHostNav.map((item) => (
              <SidebarMenuItem key={item.page}>
                <SidebarMenuButton
                  isActive={pathname.startsWith(`${base}/${item.page}`)}
                  render={<Link to={`/docker-hosts/$hostId/${item.page}`} params={{ hostId }} />}
                >
                  <item.icon />
                  <span>{item.title}</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
            ))}
          </SidebarMenu>
        </SidebarGroupContent>
      </SidebarGroup>
    </SidebarContent>
  )
}

function GlobalSidebarContent() {
  const { pathname } = useLocation()
  const runtimeMode = useRuntimeMode(useWorkspaceId())
  const systemAdmin = isSystemAdmin(useGetMe().data)
  const sections = visibleGlobalNav(runtimeMode, systemAdmin)
  const folding = sections.filter((s) => s.collapsible && s.label && s.icon)

  const renderItem = (item: GlobalNavItem) => (
    <SidebarMenuItem key={item.to}>
      <SidebarMenuButton isActive={isNavActive(item.to, pathname)} render={<Link to={item.to} />}>
        <item.icon />
        <span>{item.title}</span>
      </SidebarMenuButton>
    </SidebarMenuItem>
  )

  return (
    // pt-1: Overview has no section label above it, so it would sit 8px under the header's border; 12px gives it room.
    <SidebarContent className="pt-1">
      {sections
        .filter((s) => !folding.includes(s))
        .map((section, i) => (
          <SidebarGroup key={section.label ?? i}>
            {section.label && <SidebarGroupLabel>{section.label}</SidebarGroupLabel>}
            <SidebarGroupContent>
              <SidebarMenu>{section.items.map(renderItem)}</SidebarMenu>
            </SidebarGroupContent>
          </SidebarGroup>
        ))}
      {/* Folding sections, then Settings: the last group of the menu, no menu item pinned to the bottom (only the version). */}
      <SidebarGroup>
        <SidebarGroupContent>
          <SidebarMenu>
            {folding.map((section) => (
              <FoldingItem
                key={section.label}
                section={section}
                holdsPage={section.items.some((item) => isNavActive(item.to, pathname))}
                renderItem={renderItem}
              />
            ))}
            {globalSettingsNav.map(renderItem)}
          </SidebarMenu>
        </SidebarGroupContent>
      </SidebarGroup>
    </SidebarContent>
  )
}

/**
 * A section opened less often (`collapsible`): a parent item like the pages (icon, label, chevron) with its pages folded
 * under it. Closed until the user opens it (remembered in this browser), and opened when the current page moves into
 * it, so the active page is never hidden.
 */
function FoldingItem({
  section,
  holdsPage,
  renderItem,
}: {
  section: GlobalNavSection
  holdsPage: boolean
  renderItem: (item: GlobalNavItem) => React.ReactNode
}) {
  const label = section.label ?? ""
  const SectionIcon = section.icon ?? ChevronRight
  const [open, setOpen] = useState(() => holdsPage || readOpenSections().includes(label))
  const [heldPage, setHeldPage] = useState(holdsPage)
  if (holdsPage !== heldPage) {
    setHeldPage(holdsPage)
    if (holdsPage) setOpen(true)
  }
  const toggle = (next: boolean) => {
    setOpen(next)
    saveSectionOpen(label, next)
  }

  return (
    <Collapsible open={open} onOpenChange={toggle} render={<SidebarMenuItem />}>
      <SidebarMenuButton render={<CollapsibleTrigger />} className="group/fold">
        <SectionIcon />
        <span>{label}</span>
        <ChevronRight className="ml-auto transition-transform group-data-panel-open/fold:rotate-90" />
      </SidebarMenuButton>
      <CollapsibleContent>
        <SidebarMenuSub>{section.items.map(renderItem)}</SidebarMenuSub>
      </CollapsibleContent>
    </Collapsible>
  )
}

function ClusterSidebarContent({ clusterId }: { clusterId: string }) {
  const { pathname } = useLocation()
  const workspaceId = useWorkspaceId()
  const { data: cluster } = useGetClusterById(workspaceId, clusterId)
  // Badges until cluster resources are read: nodes and applications TimeOps knows.
  const counts: Record<string, { value: number; alert?: boolean }> = cluster
    ? { nodes: { value: cluster.nodeCount } }
    : {}
  const base = `/clusters/${clusterId}`

  return (
    <SidebarContent>
      <SidebarGroup>
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton render={<Link to="/clusters" />} className="text-muted-foreground">
              <ChevronLeft />
              <span>All clusters</span>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarGroup>
      {clusterNav.map((section) => {
        // Provisioned-cluster pages come with cluster.yaml (roadmap 5.7).
        const items = section.items.filter((item) => !item.provisionedOnly)
        if (items.length === 0) return null
        return (
          <SidebarGroup key={section.label}>
            <SidebarGroupLabel>{section.label}</SidebarGroupLabel>
            <SidebarGroupContent>
              <SidebarMenu>
                {items.map((item) => {
                  const href = item.page ? `${base}/${item.page}` : base
                  const active = item.page
                    ? pathname.startsWith(href)
                    : pathname === base || pathname === `${base}/`
                  const badge = counts[item.page]
                  return (
                    <SidebarMenuItem key={item.page}>
                      <SidebarMenuButton
                        isActive={active}
                        render={
                          item.page ? (
                            <Link
                              to="/clusters/$clusterId/$resource"
                              params={{ clusterId, resource: item.page }}
                              search={(prev) => prev}
                            />
                          ) : (
                            <Link
                              to="/clusters/$clusterId"
                              params={{ clusterId }}
                              search={(prev) => prev}
                            />
                          )
                        }
                      >
                        <item.icon />
                        <span>{item.title}</span>
                      </SidebarMenuButton>
                      {badge && (
                        <SidebarMenuBadge className={badge.alert ? "text-destructive" : undefined}>
                          {badge.value}
                        </SidebarMenuBadge>
                      )}
                    </SidebarMenuItem>
                  )
                })}
              </SidebarMenu>
            </SidebarGroupContent>
          </SidebarGroup>
        )
      })}
    </SidebarContent>
  )
}
