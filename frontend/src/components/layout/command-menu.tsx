import { useNavigate } from "@tanstack/react-router"
import { defaultFilter } from "cmdk"
import { LayoutGrid, Server, SunMoon } from "lucide-react"
import { useEffect, useState } from "react"

import { StatusDot } from "@/components/shared/status"
import {
  Command,
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from "@/components/ui/command"
import { clusterPages, globalFooterNav, isNavLink, visibleGlobalNav } from "@/config/navigation"
import { isSystemAdmin, useGetMe } from "@/hooks/api/use-auth"
import { useGetAppList } from "@/hooks/api/use-app"
import { useGetClusterById, useGetClusterList } from "@/hooks/api/use-cluster"
import { useGetDockerAppList, useGetDockerHostList } from "@/hooks/api/use-docker"
import { useRuntimeMode } from "@/hooks/api/use-navigation-settings"
import { useGetServerList } from "@/hooks/api/use-server"
import { useClusterContext } from "@/hooks/use-cluster-context"
import { useDebounced } from "@/hooks/use-debounced"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { clusterHealth } from "@/lib/cluster"
import { dockerHostHealth } from "@/lib/docker-host"
import { showsRuntime } from "@/lib/runtime-mode"
import { useThemeStore } from "@/store/theme"
import { useUiStore } from "@/store/ui"

const SEARCH_DEBOUNCE_MS = 200
const MAX_SEARCH_LENGTH = 200
/** Apps and servers offered per group; typing more narrows them. */
const RESULTS_PER_GROUP = 8

/** Items whose `value` is an id are matched by their keywords (name, host) only. */
const filter = (value: string, search: string, keywords?: string[]) =>
  defaultFilter(keywords?.length ? keywords.join(" ") : value, search)

/** ⌘K / Ctrl+K: jump to any page, Docker host, cluster, app or server. */
export function CommandMenu() {
  const open = useUiStore((s) => s.commandOpen)
  const setOpen = useUiStore((s) => s.setCommandOpen)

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

  return (
    <CommandDialog open={open} onOpenChange={setOpen}>
      {/* Mounted only while open: nothing is loaded before, and the search starts empty each time. */}
      <CommandMenuContent onClose={() => setOpen(false)} />
    </CommandDialog>
  )
}

function CommandMenuContent({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate()
  const toggleTheme = useThemeStore((s) => s.toggle)
  const systemAdmin = isSystemAdmin(useGetMe().data)
  const clusterId = useClusterContext()
  const workspaceId = useWorkspaceId()
  const runtimeMode = useRuntimeMode(workspaceId)
  const [input, setInput] = useState("")
  const typed = input.trim().slice(0, MAX_SEARCH_LENGTH)
  const search = useDebounced(typed, SEARCH_DEBOUNCE_MS)

  // Lists of a runtime the workspace hides are neither loaded nor shown (Settings → Navigation).
  const docker = showsRuntime(runtimeMode, "docker") ? workspaceId : undefined
  const kubernetes = showsRuntime(runtimeMode, "kubernetes") ? workspaceId : undefined
  const { data: hosts = [] } = useGetDockerHostList(docker)
  const { data: clusters = [] } = useGetClusterList(kubernetes)
  const { data: cluster } = useGetClusterById(workspaceId, clusterId)
  // Apps and servers can be many: searched by the Api, only once something is typed.
  const query = { search, page: 1, pageSize: RESULTS_PER_GROUP }
  const dockerApps = useGetDockerAppList(search ? docker : undefined, query)
  const apps = useGetAppList(search ? kubernetes : undefined, query)
  const servers = useGetServerList(search ? workspaceId : undefined, query)
  const searching =
    typed !== search || dockerApps.isFetching || apps.isFetching || servers.isFetching

  const go = (action: () => void) => {
    onClose()
    action()
  }

  // Planned modules (`soon`) have no page to go to.
  // Sections of a runtime the workspace hides are left out too (Settings → Navigation).
  const globalItems = [
    ...visibleGlobalNav(runtimeMode, systemAdmin).flatMap((s) => s.items),
    ...globalFooterNav,
  ].filter(isNavLink)
  // Provisioned-cluster pages come with cluster.yaml (roadmap 5.7).
  const pages = clusterPages.filter((p) => !p.provisionedOnly)

  return (
    <Command filter={filter}>
      <CommandInput
        placeholder="Search pages, apps and servers…"
        value={input}
        onValueChange={setInput}
      />
      <CommandList>
        <CommandEmpty>{searching ? "Searching…" : "No results."}</CommandEmpty>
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
        {search && Boolean(dockerApps.data?.items.length) && (
          <CommandGroup heading="Docker apps">
            {dockerApps.data?.items.map((app) => (
              <CommandItem
                key={app.id}
                value={app.id}
                keywords={[app.name]}
                onSelect={() =>
                  go(() => navigate({ to: "/docker-apps/$appId", params: { appId: app.id } }))
                }
              >
                <LayoutGrid />
                <span className="truncate">{app.name}</span>
                <Detail>{app.dockerHostName}</Detail>
              </CommandItem>
            ))}
          </CommandGroup>
        )}
        {search && Boolean(apps.data?.items.length) && (
          <CommandGroup heading="Kubernetes apps">
            {apps.data?.items.map((app) => (
              <CommandItem
                key={app.id}
                value={app.id}
                keywords={[app.name, app.namespace]}
                onSelect={() =>
                  go(() => navigate({ to: "/applications/$appId", params: { appId: app.id } }))
                }
              >
                <LayoutGrid />
                <span className="truncate">{app.name}</span>
                <Detail>{[app.clusterName, app.namespace].filter(Boolean).join(" / ")}</Detail>
              </CommandItem>
            ))}
          </CommandGroup>
        )}
        {search && Boolean(servers.data?.items.length) && (
          <CommandGroup heading="Servers">
            {servers.data?.items.map((server) => (
              <CommandItem
                key={server.id}
                value={server.id}
                keywords={[server.name, server.host]}
                onSelect={() =>
                  go(() => navigate({ to: "/servers/$serverId", params: { serverId: server.id } }))
                }
              >
                <Server />
                <span className="truncate">{server.name}</span>
                <Detail>{server.host}</Detail>
              </CommandItem>
            ))}
          </CommandGroup>
        )}
        {hosts.length > 0 && (
          <CommandGroup heading="Docker hosts">
            {hosts.map((host) => (
              <CommandItem
                key={host.id}
                value={host.id}
                keywords={["docker host", host.name]}
                onSelect={() =>
                  go(() =>
                    navigate({ to: "/docker-hosts/$hostId/overview", params: { hostId: host.id } })
                  )
                }
              >
                <StatusDot status={dockerHostHealth(host)} />
                <span className="truncate">{host.name}</span>
                <Detail>{host.serverHost}</Detail>
              </CommandItem>
            ))}
          </CommandGroup>
        )}
        {clusters.length > 0 && (
          <CommandGroup heading="Clusters">
            {clusters.map((c) => (
              <CommandItem
                key={c.id}
                value={c.id}
                keywords={["cluster", c.name]}
                onSelect={() =>
                  go(() => navigate({ to: "/clusters/$clusterId", params: { clusterId: c.id } }))
                }
              >
                <StatusDot status={clusterHealth(c.status)} />
                <span className="truncate">{c.name}</span>
                <Detail>{c.kubeVersion}</Detail>
              </CommandItem>
            ))}
          </CommandGroup>
        )}
      </CommandList>
    </Command>
  )
}

/** Where the item is (host, cluster, address), at the end of its row. */
function Detail({ children }: { children: React.ReactNode }) {
  return (
    <span className="ml-auto truncate font-mono text-xs text-subtle-foreground">{children}</span>
  )
}
