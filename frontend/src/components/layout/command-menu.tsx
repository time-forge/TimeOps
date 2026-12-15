import { useNavigate } from "@tanstack/react-router"
import { useEffect } from "react"
import { SunMoon } from "lucide-react"

import { StatusDot } from "@/components/shared/status"
import {
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from "@/components/ui/command"
import { clusterPages, isNavLink, visibleFooterNav, visibleGlobalNav } from "@/config/navigation"
import { isSystemAdmin, useGetMe } from "@/hooks/api/use-auth"
import { useGetClusterById, useGetClusterList } from "@/hooks/api/use-cluster"
import { useRuntimeMode } from "@/hooks/api/use-navigation-settings"
import { useClusterContext } from "@/hooks/use-cluster-context"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { clusterHealth } from "@/lib/cluster"
import { showsRuntime } from "@/lib/runtime-mode"
import { useThemeStore } from "@/store/theme"
import { useUiStore } from "@/store/ui"

/** ⌘K / Ctrl+K: jump to any page or cluster. */
export function CommandMenu() {
  const open = useUiStore((s) => s.commandOpen)
  const setOpen = useUiStore((s) => s.setCommandOpen)
  const navigate = useNavigate()
  const toggleTheme = useThemeStore((s) => s.toggle)
  const clusterId = useClusterContext()
  const workspaceId = useWorkspaceId()
  const runtimeMode = useRuntimeMode(workspaceId)
  const showClusters = showsRuntime(runtimeMode, "kubernetes")
  const { data: clusters = [] } = useGetClusterList(workspaceId)
  const { data: cluster } = useGetClusterById(workspaceId, clusterId)

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key.toLowerCase() === "k" && (e.metaKey || e.ctrlKey)) {
        e.preventDefault()
        setOpen(!useUiStore.getState().commandOpen)
      }
    }
    document.addEventListener("keydown", onKeyDown)
    return () => document.removeEventListener("keydown", onKeyDown)
  }, [setOpen])

  const systemAdmin = isSystemAdmin(useGetMe().data)

  const go = (action: () => void) => {
    setOpen(false)
    action()
  }

  // Planned modules (`soon`) have no page to go to.
  // Sections of a runtime the workspace hides are left out too (Settings → Navigation).
  const globalItems = [
    ...visibleGlobalNav(runtimeMode).flatMap((s) => s.items),
    ...visibleFooterNav(systemAdmin),
  ].filter(isNavLink)
  // Provisioned-cluster pages come with cluster.yaml (roadmap 5.7).
  const pages = clusterPages.filter((p) => !p.provisionedOnly)

  return (
    <CommandDialog open={open} onOpenChange={setOpen}>
      <CommandInput placeholder="Search pages and clusters…" />
      <CommandList>
        <CommandEmpty>No results.</CommandEmpty>
        {clusterId && cluster && (
          <CommandGroup heading={cluster.name}>
            {pages.map((page) => (
              <CommandItem
                key={page.page}
                value={`${cluster.name} ${page.title}`}
                onSelect={() =>
                  go(() =>
                    page.page
                      ? navigate({
                          to: "/clusters/$clusterId/$resource",
                          params: { clusterId, resource: page.page },
                        })
                      : navigate({ to: "/clusters/$clusterId", params: { clusterId } })
                  )
                }
              >
                <page.icon />
                {page.title}
              </CommandItem>
            ))}
          </CommandGroup>
        )}
        <CommandGroup heading="Theme">
          <CommandItem value="Toggle theme light dark" onSelect={() => go(toggleTheme)}>
            <SunMoon />
            Toggle theme
          </CommandItem>
        </CommandGroup>
        <CommandGroup heading="Go to">
          {globalItems.map((item) => (
            <CommandItem
              key={item.to}
              value={item.commandTitle ?? item.title}
              onSelect={() => go(() => navigate({ to: item.to }))}
            >
              <item.icon />
              {item.commandTitle ?? item.title}
            </CommandItem>
          ))}
        </CommandGroup>
        {showClusters && (
          <CommandGroup heading="Clusters">
            {clusters.map((c) => (
              <CommandItem
                key={c.id}
                value={`cluster ${c.name}`}
                onSelect={() =>
                  go(() => navigate({ to: "/clusters/$clusterId", params: { clusterId: c.id } }))
                }
              >
                <StatusDot status={clusterHealth(c.status)} />
                {c.name}
                <span className="ml-auto font-mono text-xs text-muted-foreground">
                  {c.kubeVersion}
                </span>
              </CommandItem>
            ))}
          </CommandGroup>
        )}
      </CommandList>
    </CommandDialog>
  )
}
