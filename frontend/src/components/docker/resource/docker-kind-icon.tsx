import { Box, Globe, HardDrive, Layers, Network, Server, type LucideIcon } from "lucide-react"

import type { DockerNodeKind } from "@/lib/docker-app-graph"
import { cn } from "@/lib/utils"

/** Decorative icon, colour and short label of each kind of node in a Docker application's resources. */
const KIND: Record<DockerNodeKind, { icon: LucideIcon; tone: string; label: string }> = {
  app: { icon: Layers, tone: "text-primary", label: "app" },
  service: { icon: Server, tone: "text-primary", label: "svc" },
  container: { icon: Box, tone: "text-success", label: "ctr" },
  network: { icon: Network, tone: "text-info", label: "net" },
  volume: { icon: HardDrive, tone: "text-muted-foreground", label: "vol" },
  domain: { icon: Globe, tone: "text-info", label: "dns" },
}

/** The icon with the short kind label under it; the application gets a disc. */
export function DockerKindIcon({ kind, className }: { kind: DockerNodeKind; className?: string }) {
  const { icon: Glyph, tone, label } = KIND[kind]
  if (kind === "app")
    return (
      <div
        className={cn(
          "flex size-8 shrink-0 items-center justify-center rounded-full border border-primary/20 bg-primary/10",
          className
        )}
      >
        <Glyph className="size-4 text-primary" aria-hidden />
      </div>
    )
  return (
    <div className={cn("flex w-9 shrink-0 flex-col items-center justify-center", className)}>
      <Glyph className={cn("size-5", tone)} aria-hidden />
      <span className="mt-0.5 font-mono text-xs leading-tight font-bold text-muted-foreground uppercase">
        {label}
      </span>
    </div>
  )
}
