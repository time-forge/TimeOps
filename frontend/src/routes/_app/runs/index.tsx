import { Link, createFileRoute } from "@tanstack/react-router"

import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { RunStatusBadge, ToneBadge } from "@/components/shared/status"
import { Card } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetRunList } from "@/hooks/api/use-run"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatDuration, stepCountLabel } from "@/lib/format"

export const Route = createFileRoute("/_app/runs/")({
  component: RunsPage,
})

function RunsPage() {
  const workspaceId = useWorkspaceId()
  const { data: runs, isLoading, error } = useGetRunList(workspaceId)

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Runs"
        description="Profiles applied to servers, with their step results and logs."
      />
      <QueryState isLoading={isLoading} error={error} />
      {runs && runs.length === 0 && (
        <p className="text-sm text-muted-foreground">
          No runs yet. Open a server and choose “Run profile”.
        </p>
      )}
      {runs && runs.length > 0 && (
        <Card className="py-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Profile</TableHead>
                <TableHead>Server</TableHead>
                <TableHead>Mode</TableHead>
                <TableHead>Status</TableHead>
                <TableHead>Steps</TableHead>
                <TableHead>By</TableHead>
                <TableHead className="text-right">Queued</TableHead>
                <TableHead className="text-right">Duration</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {runs.map((run) => (
                <TableRow key={run.id}>
                  <TableCell>
                    <Link
                      to="/runs/$runId"
                      params={{ runId: run.id }}
                      className="font-mono text-xs font-medium hover:underline"
                    >
                      {run.profile}
                    </Link>
                  </TableCell>
                  <TableCell className="text-sm">{run.serverName}</TableCell>
                  <TableCell>
                    <ToneBadge tone={run.checkMode ? "info" : "muted"}>
                      {run.checkMode ? "plan" : "apply"}
                    </ToneBadge>
                  </TableCell>
                  <TableCell>
                    <RunStatusBadge status={run.status} />
                  </TableCell>
                  <TableCell className="font-mono text-xs text-muted-foreground">
                    {run.countOk + run.countChanged + run.countFailed + run.countSkipped}/
                    {run.stepCount} · {run.countChanged} {stepCountLabel("changed", run.checkMode)}
                    {run.countFailed > 0 && (
                      <span className="text-destructive"> · {run.countFailed} failed</span>
                    )}
                  </TableCell>
                  <TableCell className="text-xs text-muted-foreground">{run.triggeredBy}</TableCell>
                  <TableCell className="text-right text-xs text-muted-foreground">
                    {formatAgo(run.queuedAt)}
                  </TableCell>
                  <TableCell className="text-right font-mono text-xs">
                    {run.startedAt ? formatDuration(run.startedAt, run.finishedAt) : "—"}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Card>
      )}
    </div>
  )
}
