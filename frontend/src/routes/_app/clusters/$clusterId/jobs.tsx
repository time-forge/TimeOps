import { createFileRoute } from "@tanstack/react-router"
import { CalendarClock } from "lucide-react"

import { Mono, StatusPill } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import type { Tone } from "@/components/shared/status"
import { formatDuration } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/$clusterId/jobs")({
  component: JobsPage,
})

const jobTone = (status: string): Tone =>
  status === "Complete"
    ? "success"
    : status === "Failed"
      ? "danger"
      : status === "Running"
        ? "info"
        : "muted"

function JobsPage() {
  return (
    <ResourceListPage
      kind="jobs"
      title="Jobs"
      description="Run-to-completion workloads (migrations, backups, CronJob runs)."
      icon={CalendarClock}
      tone={(j) => jobTone(j.status)}
      searchText={(j) => j.status}
      columns={[
        {
          id: "status",
          header: "Status",
          cell: (j) => <StatusPill tone={jobTone(j.status)}>{j.status}</StatusPill>,
          sort: (j) => j.status,
        },
        {
          id: "completions",
          header: "Completions",
          cell: (j) => (
            <Mono>
              {j.succeeded}/{j.completions ?? 1}
              {j.failed > 0 && <span className="text-destructive"> ({j.failed} failed)</span>}
            </Mono>
          ),
          sort: (j) => j.succeeded,
        },
        {
          id: "duration",
          header: "Duration",
          cell: (j) => (
            <Mono muted>{j.startedAt ? formatDuration(j.startedAt, j.completedAt) : "—"}</Mono>
          ),
        },
      ]}
    />
  )
}
