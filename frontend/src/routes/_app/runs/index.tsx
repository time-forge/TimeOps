import { createFileRoute } from "@tanstack/react-router"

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
import { formatAgo, formatDuration } from "@/lib/format"

export const Route = createFileRoute("/_app/runs/")({
  component: RunsPage,
})

function RunsPage() {
  const { data: runs, isLoading, error } = useGetRunList()

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Runs"
        description="Provisioning, build and deploy runs with their step results."
      />
      <QueryState isLoading={isLoading} error={error} />
      {runs && (
        <Card className="py-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Run</TableHead>
                <TableHead>Kind</TableHead>
                <TableHead>Target</TableHead>
                <TableHead>Status</TableHead>
                <TableHead>Steps</TableHead>
                <TableHead className="text-right">Started</TableHead>
                <TableHead className="text-right">Duration</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {runs.map((run) => (
                <TableRow key={run.id}>
                  <TableCell className="font-mono text-xs">{run.id}</TableCell>
                  <TableCell>
                    <ToneBadge tone="muted">{run.kind}</ToneBadge>
                  </TableCell>
                  <TableCell className="text-sm">{run.target}</TableCell>
                  <TableCell>
                    <RunStatusBadge status={run.status} />
                  </TableCell>
                  <TableCell className="font-mono text-xs text-muted-foreground">
                    {run.steps.total} total · {run.steps.changed} changed
                    {run.steps.failed > 0 && (
                      <span className="text-destructive"> · {run.steps.failed} failed</span>
                    )}
                  </TableCell>
                  <TableCell className="text-right text-xs text-muted-foreground">
                    {formatAgo(run.startedAt)}
                  </TableCell>
                  <TableCell className="text-right font-mono text-xs">
                    {formatDuration(run.startedAt, run.finishedAt)}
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
