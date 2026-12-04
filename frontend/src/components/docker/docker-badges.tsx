import type {
  DockerAppRunMode,
  DockerContainer,
  DockerPlannedAction,
  DockerPlannedChange,
} from "@/@types/models"
import { ToneBadge, type Tone } from "@/components/shared/status"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"

const MODE_TONES: Record<DockerAppRunMode, Tone> = {
  plan: "info",
  apply: "muted",
  uninstall: "warning",
}

export function DockerRunModeBadge({ mode }: { mode: DockerAppRunMode }) {
  return <ToneBadge tone={MODE_TONES[mode]}>{mode}</ToneBadge>
}

/** Container state as `docker compose ps` reports it; health when the service has a check. */
export function ContainerStateBadge({ state, health }: { state: string; health: string }) {
  const tone: Tone =
    state === "running"
      ? health === "unhealthy"
        ? "danger"
        : health === "starting"
          ? "warning"
          : "success"
      : state === "exited" || state === "dead"
        ? "danger"
        : "muted"
  return <ToneBadge tone={tone}>{health ? `${state} (${health})` : state}</ToneBadge>
}

export function ContainerTable({
  containers,
  empty,
}: {
  containers: DockerContainer[]
  empty: string
}) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead className="px-3">Service</TableHead>
          <TableHead className="px-3">State</TableHead>
          <TableHead className="px-3">Image</TableHead>
          <TableHead className="px-3">Container</TableHead>
          <TableHead className="px-3">Status</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {containers.length === 0 && (
          <TableRow className="hover:bg-transparent">
            <TableCell colSpan={5} className="px-3 py-4 text-center text-muted-foreground">
              {empty}
            </TableCell>
          </TableRow>
        )}
        {containers.map((c) => (
          <TableRow key={c.name}>
            <TableCell className="px-3 font-semibold">{c.service}</TableCell>
            <TableCell className="px-3">
              <ContainerStateBadge state={c.state} health={c.health} />
            </TableCell>
            <TableCell className="px-3 font-mono">{c.image}</TableCell>
            <TableCell className="px-3 font-mono text-subtle-foreground">{c.name}</TableCell>
            <TableCell className="px-3 text-subtle-foreground">{c.status}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  )
}

const ACTION_TONES: Record<DockerPlannedAction, Tone> = {
  unchanged: "muted",
  start: "info",
  pull: "info",
  create: "success",
  recreate: "warning",
  remove: "danger",
}

export function PlannedActionBadge({ action }: { action: DockerPlannedAction }) {
  return <ToneBadge tone={ACTION_TONES[action]}>{action}</ToneBadge>
}

/** What `compose up --dry-run` reported; "recreate" means the service is interrupted during the apply. */
export function ChangesTable({
  changes,
  empty,
}: {
  changes: DockerPlannedChange[]
  empty: string
}) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead className="px-3">Action</TableHead>
          <TableHead className="px-3">Kind</TableHead>
          <TableHead className="px-3">Service</TableHead>
          <TableHead className="px-3">Name</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {changes.length === 0 && (
          <TableRow className="hover:bg-transparent">
            <TableCell colSpan={4} className="px-3 py-4 text-center text-muted-foreground">
              {empty}
            </TableCell>
          </TableRow>
        )}
        {changes.map((c) => (
          <TableRow key={`${c.kind}/${c.name}`}>
            <TableCell className="px-3">
              <PlannedActionBadge action={c.action} />
            </TableCell>
            <TableCell className="px-3 text-subtle-foreground">{c.kind}</TableCell>
            <TableCell className="px-3 font-semibold">{c.service ?? "—"}</TableCell>
            <TableCell className="px-3 font-mono text-subtle-foreground">{c.name}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  )
}
