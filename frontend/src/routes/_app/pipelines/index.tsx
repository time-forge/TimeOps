import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Workflow } from "lucide-react"

import type { Pipeline } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { ErrorBanner } from "@/components/shared/error-banner"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useDeletePipeline,
  useGetPipelineList,
  useStartPipelineRun,
} from "@/hooks/api/use-pipeline"
import { isActive } from "@/hooks/api/use-run"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/pipelines/")({
  component: PipelinesPage,
})

const COLUMNS = 6
const SKELETON_ROWS = 4

/** The pipelines of the workspace with their newest run (docs/user-guide/pipelines.md). */
function PipelinesPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data, isLoading, error } = useGetPipelineList(workspaceId)
  const start = useStartPipelineRun(workspaceId)
  const remove = useDeletePipeline(workspaceId)
  const [deleting, setDeleting] = useState<Pipeline | null>(null)
  const pipelines = data ?? []

  const run = (pipeline: Pipeline) =>
    start.mutate(pipeline.id, {
      onSuccess: (started) =>
        void navigate({ to: "/pipeline-runs/$runId", params: { runId: started.id } }),
    })

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Pipelines"
        meta={<PageCount>{data ? `${data.length} pipelines` : "…"}</PageCount>}
        description="Build one or more images from your repositories, all under one tag."
        actions={
          <Button render={<Link to="/pipelines/new" />}>
            <Icon name="add" data-icon="inline-start" />
            New pipeline
          </Button>
        }
      />

      {error && <ErrorBanner message={getErrorMessage(error)} />}

      <DataListCard>
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead className="px-4">Name</TableHead>
              <TableHead className="px-4">Last run</TableHead>
              <TableHead className="px-4">Tag</TableHead>
              <TableHead className="px-4">Status</TableHead>
              <TableHead className="px-4">Started</TableHead>
              <TableHead className="px-4" />
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              <LoadingSkeleton
                type="table"
                columns={COLUMNS}
                rows={SKELETON_ROWS}
                actions
                cellClassName="px-4"
              />
            ) : pipelines.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Workflow className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No pipelines yet</p>
                    <p className="text-xs">
                      A pipeline is a YAML file that says which repositories to build into which
                      images.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              pipelines.map((pipeline) => {
                const last = pipeline.lastRun
                const active = Boolean(last && isActive(last))
                return (
                  <TableRow key={pipeline.id}>
                    <TableCell className="px-4 py-3">
                      <Link
                        to="/pipelines/$pipelineId"
                        params={{ pipelineId: pipeline.id }}
                        className="font-semibold hover:underline"
                      >
                        {pipeline.name}
                      </Link>
                    </TableCell>
                    <TableCell className="px-4">
                      {last ? (
                        <Link
                          to="/pipeline-runs/$runId"
                          params={{ runId: last.id }}
                          className="font-mono hover:underline"
                        >
                          #{last.number}
                        </Link>
                      ) : (
                        <span className="text-muted-foreground">Never ran</span>
                      )}
                    </TableCell>
                    <TableCell className="px-4 font-mono text-subtle-foreground">
                      {last?.tag ?? "—"}
                    </TableCell>
                    <TableCell className="px-4">
                      {last ? <RunStatusBadge status={last.status} /> : "—"}
                    </TableCell>
                    <TableCell className="px-4 text-muted-foreground">
                      {last ? formatAgo(last.queuedAt) : "—"}
                    </TableCell>
                    <TableCell className="px-4">
                      <div className="flex justify-end gap-1">
                        <IconButton
                          icon="play"
                          label={`Run ${pipeline.name}`}
                          disabled={active || start.isPending}
                          onClick={() => run(pipeline)}
                        />
                        <IconButton
                          icon="delete"
                          tone="danger"
                          label={`Delete ${pipeline.name}`}
                          disabled={active}
                          onClick={() => setDeleting(pipeline)}
                        />
                      </div>
                    </TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title="Delete pipeline"
        subtitle="This action cannot be undone."
        description="The pipeline and the history of its runs are deleted. The builds they started, their logs and the images stay."
        confirmText={deleting?.name}
        confirmLabel="Delete pipeline"
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        onConfirm={() =>
          deleting && remove.mutate(deleting.id, { onSuccess: () => setDeleting(null) })
        }
      />
    </ListPage>
  )
}
