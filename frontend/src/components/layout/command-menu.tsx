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
import { clusterPages, globalFooterNav, globalNav } from "@/config/navigation"
import { useGetClusterById, useGetClusterList } from "@/hooks/api/use-cluster"
import { useClusterContext } from "@/hooks/use-cluster-context"
import { useThemeStore } from "@/store/theme"
import { useUiStore } from "@/store/ui"

/** ⌘K / Ctrl+K: jump to any page or cluster. */
export function CommandMenu() {
  const open = useUiStore((s) => s.commandOpen)
  const setOpen = useUiStore((s) => s.setCommandOpen)
  const navigate = useNavigate()
  const toggleTheme = useThemeStore((s) => s.toggle)
  const clusterId = useClusterContext()
  const { data: clusters = [] } = useGetClusterList()
  const { data: cluster } = useGetClusterById(clusterId ?? "")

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

  const go = (action: () => void) => {
    setOpen(false)
    action()
  }

  const globalItems = [...globalNav.flatMap((s) => s.items), ...globalFooterNav]
  const pages = clusterPages.filter((p) => !p.provisionedOnly || cluster?.source === "provisioned")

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
              value={item.title}
              onSelect={() => go(() => navigate({ to: item.to }))}
            >
              <item.icon />
              {item.title}
            </CommandItem>
          ))}
        </CommandGroup>
        <CommandGroup heading="Clusters">
          {clusters.map((c) => (
            <CommandItem
              key={c.id}
              value={`cluster ${c.name}`}
              onSelect={() =>
                go(() => navigate({ to: "/clusters/$clusterId", params: { clusterId: c.id } }))
              }
            >
              <StatusDot status={c.status} />
              {c.name}
              <span className="ml-auto font-mono text-xs text-muted-foreground">{c.version}</span>
            </CommandItem>
          ))}
        </CommandGroup>
      </CommandList>
    </CommandDialog>
  )
}
