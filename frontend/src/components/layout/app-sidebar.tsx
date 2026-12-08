import { Link, useLocation } from "@tanstack/react-router"
import { ChevronLeft } from "lucide-react"

import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarMenu,
  SidebarMenuBadge,
  SidebarMenuButton,
  SidebarMenuItem,
} from "@/components/ui/sidebar"
import { Badge } from "@/components/ui/badge"
import {
  clusterNav,
  globalFooterNav,
  isNavLink,
  visibleGlobalNav,
  type GlobalNavItem,
} from "@/config/navigation"
import { useGetClusterById } from "@/hooks/api/use-cluster"
import { useRuntimeMode } from "@/hooks/api/use-navigation-settings"
import { useClusterContext } from "@/hooks/use-cluster-context"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

export function AppSidebar() {
  const clusterId = useClusterContext()
  return (
    <Sidebar className="top-(--header-height) h-[calc(100svh-var(--header-height))]!">
      {clusterId ? <ClusterSidebarContent clusterId={clusterId} /> : <GlobalSidebarContent />}
    </Sidebar>
  )
}

function GlobalSidebarContent() {
  const { pathname } = useLocation()
  const runtimeMode = useRuntimeMode(useWorkspaceId())
  const isActive = (to: string) => (to === "/" ? pathname === "/" : pathname.startsWith(to))

  const renderItem = (item: GlobalNavItem) =>
    isNavLink(item) ? (
      <SidebarMenuItem key={item.title}>
        <SidebarMenuButton isActive={isActive(item.to)} render={<Link to={item.to} />}>
          <item.icon />
          <span>{item.title}</span>
        </SidebarMenuButton>
      </SidebarMenuItem>
    ) : (
      // Planned module: visible so people see where TimeOps is going, but not a link.
      <SidebarMenuItem key={item.title}>
        <SidebarMenuButton
          aria-disabled
          title={item.soon}
          tooltip={`${item.title}: ${item.soon}`}
          className="cursor-default hover:bg-transparent active:bg-transparent"
        >
          <item.icon />
          <span>{item.title}</span>
        </SidebarMenuButton>
        <SidebarMenuBadge>
          <Badge variant="outline" className="h-5 px-1.5 text-xs font-normal text-muted-foreground">
            Soon
          </Badge>
        </SidebarMenuBadge>
      </SidebarMenuItem>
    )

  return (
    <>
      <SidebarContent>
        {visibleGlobalNav(runtimeMode).map((section, i) => (
          <SidebarGroup key={section.label ?? i}>
            {section.label && <SidebarGroupLabel>{section.label}</SidebarGroupLabel>}
            <SidebarGroupContent>
              <SidebarMenu>{section.items.map(renderItem)}</SidebarMenu>
            </SidebarGroupContent>
          </SidebarGroup>
        ))}
      </SidebarContent>
      <SidebarFooter>
        <SidebarMenu>{globalFooterNav.map(renderItem)}</SidebarMenu>
      </SidebarFooter>
    </>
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
