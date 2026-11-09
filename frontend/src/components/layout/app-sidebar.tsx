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
import { clusterNav, globalFooterNav, globalNav, type GlobalNavItem } from "@/config/navigation"
import { useGetClusterById } from "@/hooks/api/use-cluster"
import { useGetEvents, useGetNodes, useGetPods } from "@/hooks/api/use-kube"
import { useClusterContext } from "@/hooks/use-cluster-context"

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
  const isActive = (to: string) => (to === "/" ? pathname === "/" : pathname.startsWith(to))

  const renderItem = (item: GlobalNavItem) => (
    <SidebarMenuItem key={item.to}>
      <SidebarMenuButton isActive={isActive(item.to)} render={<Link to={item.to} />}>
        <item.icon />
        <span>{item.title}</span>
      </SidebarMenuButton>
    </SidebarMenuItem>
  )

  return (
    <>
      <SidebarContent>
        {globalNav.map((section, i) => (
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
  const { data: cluster } = useGetClusterById(clusterId)
  const counts = useClusterCounts(clusterId)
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
        const items = section.items.filter(
          (item) => !item.provisionedOnly || cluster?.source === "provisioned"
        )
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

/** Sidebar badges: node count, pod count (red when some pods are unhealthy), warning events. */
function useClusterCounts(clusterId: string): Record<string, { value: number; alert?: boolean }> {
  const { data: nodes } = useGetNodes(clusterId)
  const { data: pods } = useGetPods(clusterId)
  const { data: events } = useGetEvents(clusterId)
  const unhealthyPods =
    pods?.filter((p) => p.phase !== "Running" && p.phase !== "Succeeded").length ?? 0
  const warnings = events?.filter((e) => e.type === "Warning").length ?? 0

  return {
    ...(nodes && { nodes: { value: nodes.length } }),
    ...(pods && { pods: { value: pods.length, alert: unhealthyPods > 0 } }),
    ...(warnings > 0 && { events: { value: warnings, alert: true } }),
  }
}
