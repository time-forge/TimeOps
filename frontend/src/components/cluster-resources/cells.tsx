import { Link } from "@tanstack/react-router"

import type { PodContainer } from "@/@types/models"
import { type Tone, ToneBadge } from "@/components/shared/status"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { formatCpu, formatMemory, readyTone } from "@/lib/cluster-resource"
import { percent } from "@/lib/format"
import { cn } from "@/lib/utils"

const toneText: Record<Tone, string> = {
  success: "text-success",
  warning: "text-warning",
  danger: "text-destructive",
  info: "text-info",
  muted: "text-muted-foreground",
}

/** "2/3" coloured by readiness (reference: Ready column). */
export function ReadyCell({ ready, total }: { ready: number; total: number }) {
  return (
    <span className={cn("font-mono font-semibold", toneText[readyTone(ready, total)])}>
      {ready}/{total}
    </span>
  )
}

/** Status badge with a dot (reference: pod status pill). */
export function StatusPill({ tone, children }: { tone: Tone; children: React.ReactNode }) {
  return (
    <ToneBadge tone={tone} className="gap-1.5 rounded-full px-2.5">
      <span
        className={cn("size-1.5 rounded-full bg-current", tone === "danger" && "animate-pulse")}
      />
      {children}
    </ToneBadge>
  )
}

/** Restart count, highlighted when above zero. */
export function RestartsCell({ restarts }: { restarts: number }) {
  return restarts > 0 ? (
    <ToneBadge tone="danger" className="font-bold">
      {restarts}
    </ToneBadge>
  ) : (
    <span className="font-mono text-muted-foreground">0</span>
  )
}

/**
 * CPU / memory usage (reference: CPU / Memory gauges). The bar shows usage against `capacity` when given (nodes);
 * pods have no capacity here, so only the values are shown.
 */
export function UsageCell({
  cpu,
  memory,
  cpuCapacity,
  memoryCapacity,
}: {
  cpu: number | null | undefined
  memory: number | null | undefined
  cpuCapacity?: number | null
  memoryCapacity?: number | null
}) {
  if (cpu == null && memory == null) return <span className="text-muted-foreground">—</span>
  return (
    <div className="w-28 space-y-1">
      <UsageLine
        label="CPU"
        value={formatCpu(cpu)}
        share={cpu != null && cpuCapacity ? percent(cpu, cpuCapacity) : null}
      />
      <UsageLine
        label="Mem"
        value={formatMemory(memory)}
        share={memory != null && memoryCapacity ? percent(memory, memoryCapacity) : null}
      />
    </div>
  )
}

function UsageLine({
  label,
  value,
  share,
}: {
  label: string
  value: string
  share: number | null
}) {
  return (
    <div>
      <div className="flex items-center justify-between font-mono text-[10px]">
        <span className="text-muted-foreground">{label}</span>
        <span className="font-medium text-primary">
          {value}
          {share !== null && <span className="text-muted-foreground"> ({share}%)</span>}
        </span>
      </div>
      {share !== null && (
        <div className="h-1 w-full overflow-hidden rounded-full bg-muted">
          <div
            className="h-1 rounded-full bg-primary"
            style={{ width: `${Math.min(share, 100)}%` }}
          />
        </div>
      )}
    </div>
  )
}

/** A short list of mono chips (hosts, images, ports), "—" when empty. */
export function ChipList({ items, max = 3 }: { items: string[]; max?: number }) {
  if (items.length === 0) return <span className="text-muted-foreground">—</span>
  return (
    <div className="flex max-w-72 flex-wrap gap-1">
      {items.slice(0, max).map((item) => (
        <span
          key={item}
          className="truncate rounded border bg-muted/40 px-1.5 py-0.5 font-mono text-[10px]"
        >
          {item}
        </span>
      ))}
      {items.length > max && (
        <span
          className="font-mono text-[10px] text-muted-foreground"
          title={items.slice(max).join(", ")}
        >
          +{items.length - max}
        </span>
      )}
    </div>
  )
}

export function Mono({ children, muted = false }: { children: React.ReactNode; muted?: boolean }) {
  return (
    <span className={cn("font-mono text-[11px]", muted && "text-muted-foreground")}>
      {children ?? "—"}
    </span>
  )
}

/** Circle colour of a container (Lens "Containers" column). */
function containerTone(c: PodContainer): Tone {
  if (c.state === "running") return c.ready ? "success" : "warning"
  if (c.state === "terminated") return c.exitCode === 0 ? "muted" : "danger"
  if (c.state === "waiting") return c.reason && FAILING_REASONS.has(c.reason) ? "danger" : "warning"
  return "muted"
}

/** Waiting reasons that mean the container cannot start (red, not amber). */
const FAILING_REASONS = new Set([
  "CrashLoopBackOff",
  "ErrImagePull",
  "ImagePullBackOff",
  "InvalidImageName",
  "CreateContainerConfigError",
  "CreateContainerError",
  "RunContainerError",
])

const circleTone: Record<Tone, string> = {
  success: "bg-success",
  warning: "bg-warning",
  danger: "bg-destructive",
  info: "bg-info",
  muted: "bg-muted-foreground/50",
}

/** One circle per container (Lens "Containers" column); hover shows its name, state and reason. */
export function ContainersCell({ containers }: { containers: PodContainer[] }) {
  if (containers.length === 0) return <span className="text-muted-foreground">—</span>
  return (
    <div className="flex flex-wrap items-center gap-1">
      {containers.map((c) => (
        <Tooltip key={c.name}>
          <TooltipTrigger
            render={<span aria-label={`${c.name}: ${c.state}`} className="cursor-default p-0.5" />}
          >
            <span className={cn("block size-2.5 rounded-full", circleTone[containerTone(c)])} />
          </TooltipTrigger>
          <TooltipContent className="font-mono text-[11px]">
            <div className="font-semibold">{c.name}</div>
            <div>
              {c.state}
              {c.state === "running" && (c.ready ? ", ready" : ", not ready")}
              {c.reason && ` (${c.reason})`}
              {c.exitCode !== null && ` · exit ${c.exitCode}`}
            </div>
            {c.restartCount > 0 && <div>{c.restartCount} restarts</div>}
          </TooltipContent>
        </Tooltip>
      ))}
    </div>
  )
}

/** Owner kinds with a page of their own (the link keeps `?ns=`). */
const OWNER_PAGES: Record<string, string> = {
  Job: "jobs",
  DaemonSet: "daemonsets",
  StatefulSet: "statefulsets",
  Deployment: "deployments",
}

/** Lens "Controlled By": the owner's kind, linked to its page when TimeOps has one; hover shows its name. */
export function ControlledByCell({
  clusterId,
  kind,
  name,
}: {
  clusterId: string
  kind: string | null
  name: string | null
}) {
  if (!kind) return <span className="text-muted-foreground">—</span>
  const page = OWNER_PAGES[kind]
  return page ? (
    <Link
      to="/clusters/$clusterId/$resource"
      params={{ clusterId, resource: page }}
      search={(prev: Record<string, unknown>) => prev}
      title={name ?? undefined}
      className="text-primary hover:underline"
    >
      {kind}
    </Link>
  ) : (
    <span title={name ?? undefined}>{kind}</span>
  )
}
