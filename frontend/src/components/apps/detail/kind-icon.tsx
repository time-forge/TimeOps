import {
  Box,
  Boxes,
  CalendarClock,
  FileCog,
  Globe,
  HardDrive,
  KeyRound,
  Layers,
  Network,
  RotateCw,
  Timer,
  type LucideIcon,
} from "lucide-react"

import { kindLabel } from "@/lib/app-tree"
import { cn } from "@/lib/utils"

/** Decorative kind icons and colours of the graph (reference: ArgoResourceNode). */
const KIND_ICON: Record<string, { icon: LucideIcon; className: string }> = {
  Deployment: { icon: RotateCw, className: "text-primary" },
  StatefulSet: { icon: RotateCw, className: "text-primary" },
  DaemonSet: { icon: RotateCw, className: "text-primary" },
  ReplicaSet: { icon: Layers, className: "text-info" },
  Pod: { icon: Boxes, className: "text-success" },
  Service: { icon: Network, className: "text-info" },
  Endpoints: { icon: Network, className: "text-muted-foreground" },
  Ingress: { icon: Globe, className: "text-info" },
  ConfigMap: { icon: FileCog, className: "text-muted-foreground" },
  Secret: { icon: KeyRound, className: "text-warning" },
  Job: { icon: Timer, className: "text-primary" },
  CronJob: { icon: CalendarClock, className: "text-primary" },
  PersistentVolumeClaim: { icon: HardDrive, className: "text-muted-foreground" },
}

/** The icon with the short kind label under it (`deploy`, `svc`); EndpointSlices get the reference's "ES" disc. */
export function KindIcon({ kind, className }: { kind: string; className?: string }) {
  const label = kindLabel(kind)
  if (kind === "EndpointSlice") {
    return (
      <div className={cn("flex w-9 flex-col items-center justify-center", className)}>
        <div className="flex size-5 items-center justify-center rounded-full bg-muted-foreground/20 text-[9px] font-bold text-muted-foreground">
          ES
        </div>
        <span className="mt-0.5 font-mono text-[7px] leading-tight font-bold text-muted-foreground uppercase">
          {label}
        </span>
      </div>
    )
  }
  const { icon: Glyph, className: tone } = KIND_ICON[kind] ?? {
    icon: Box,
    className: "text-muted-foreground",
  }
  return (
    <div className={cn("flex w-9 flex-col items-center justify-center", className)}>
      <Glyph className={cn("size-5", tone)} aria-hidden />
      <span className="mt-0.5 max-w-9 truncate font-mono text-[9px] leading-tight font-bold text-muted-foreground uppercase">
        {label}
      </span>
    </div>
  )
}

/** The application's own icon (root of the graph): a disc like Argo CD's. */
export function AppIcon({ className }: { className?: string }) {
  return (
    <div
      className={cn(
        "flex size-8 items-center justify-center rounded-full border border-primary/20 bg-primary/10",
        className
      )}
    >
      <Layers className="size-4 text-primary" aria-hidden />
    </div>
  )
}
