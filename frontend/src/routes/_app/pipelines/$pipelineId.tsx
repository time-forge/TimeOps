import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { z } from "zod"

import type { PipelineDetail } from "@/@types/models"
import { PipelineEditor } from "@/components/pipelines/pipeline-editor"
import { TablePagination } from "@/components/shared/data-list"
import { ErrorBanner } from "@/components/shared/error-banner"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageTabs } from "@/components/shared/page-tabs"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useGetPipelineById,
  useGetPipelineRunList,
  useUpdatePipeline,
} from "@/hooks/api/use-pipeline"
import { isActive } from "@/hooks/api/use-run"
import { usePipelineStart } from "@/hooks/use-pipeline-start"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, isPageSize } from "@/lib/data-list"
import { formatAgo, formatDuration } from "@/lib/format"

const TABS = ["runs", "file"] as const
const COLUMNS = 6
const SKELETON_ROWS = 4
const SHORT_SHA = 7

const searchSchema = z.object({
  tab: z.enum(TABS).optional().catch(undefined),
  page: z.coerce.number().int().min(1).max(MAX_PAGE).optional().catch(undefined),
  pageSize: z.coerce.number().int().refine(isPageSize).optional().catch(undefined),
})

export const Route = createFileRoute("/_app/pipelines/$pipelineId")({
  validateSearch: searchSchema,
  component: PipelinePage,
})

/** One pipeline: its runs, and its file. */
function PipelinePage() {
  const { pipelineId } = Route.useParams()
  const { tab = "runs" } = Route.useSearch()
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data, isLoading } = useGetPipelineById(workspaceId, pipelineId)
  const start = usePipelineStart(workspaceId)

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading pipeline…</div>
  if (!data) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Pipeline not found</p>
        <Button variant="outline" render={<Link to="/pipelines" />}>
          <Icon name="back" data-icon="inline-start" />
          Back to pipelines
        </Button>
      </div>
    )
  }

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 sm:flex-row sm:items-end">
        <div className="space-y-1.5">
          <Link
            to="/pipelines"
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <Icon name="back" className="size-3.5" />
            Pipelines
          </Link>
          <h1 className="text-page-title">{data.pipeline.name}</h1>
        </div>
        <Button disabled={start.isPending} onClick={() => start.start(pipelineId)}>
          {start.isPending ? (
            <Spinner data-icon="inline-start" />
          ) : (
            <Icon name="play" data-icon="inline-start" />
          )}
          Run
        </Button>
      </div>
      <PageTabs
        value={tab}
        onValueChange={(next) => void navigate({ to: ".", search: { tab: next }, replace: true })}
        tabs={[
          { value: "runs", label: "Runs" },
          { value: "file", label: "File" },
        ]}
      />
      {tab === "runs" ? (
        <RunsTab workspaceId={workspaceId} pipelineId={pipelineId} />
      ) : (
        <FileTab key={pipelineId} workspaceId={workspaceId} detail={data} />
      )}
      {start.dialog}
    </div>
  )
}

function RunsTab({ workspaceId, pipelineId }: { workspaceId: string; pipelineId: string }) {
  const navigate = useNavigate()
  const search = Route.useSearch()
  const page = search.page ?? 1
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const { data, isLoading, error } = useGetPipelineRunList(workspaceId, pipelineId, {
    page,
    pageSize,
  })
  const setSearch = (next: { page?: number; pageSize?: number }) =>
    void navigate({ to: ".", search: (prev) => ({ ...prev, ...next }), replace: true })

  if (error) return <ErrorBanner message={getErrorMessage(error)} />
  return (
    <div className="overflow-hidden rounded-xl border bg-card">
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead className="px-4">Run</TableHead>
            <TableHead className="px-4">Tag</TableHead>
            <TableHead className="px-4">Status</TableHead>
            <TableHead className="px-4">Commits</TableHead>
            <TableHead className="px-4">Started</TableHead>
            <TableHead className="px-4">Duration</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {isLoading ? (
            <LoadingSkeleton
              type="table"
              columns={COLUMNS}
              rows={SKELETON_ROWS}
              cellClassName="px-4"
            />
          ) : !data?.items.length ? (
            <TableRow className="hover:bg-transparent">
              <TableCell colSpan={COLUMNS} className="py-10 text-center text-muted-foreground">
                This pipeline has not run yet.
              </TableCell>
            </TableRow>
          ) : (
            data.items.map((item) => (
              <TableRow key={item.id}>
                <TableCell className="px-4 py-3">
                  <Link
                    to="/pipeline-runs/$runId"
                    params={{ runId: item.id }}
                    className="font-mono font-semibold hover:underline"
                  >
                    #{item.number}
                  </Link>
                </TableCell>
                <TableCell className="px-4 font-mono text-subtle-foreground">
                  {item.tag}
                  {item.deployOfRunId && (
                    <span className="ml-2 font-sans text-muted-foreground">deployed again</span>
                  )}
                </TableCell>
                <TableCell className="px-4">
                  <RunStatusBadge status={item.status} />
                </TableCell>
                <TableCell className="max-w-72 truncate px-4 font-mono text-subtle-foreground">
                  {item.sources
                    .map((s) => `${s.name} ${s.commit?.slice(0, SHORT_SHA) ?? "—"}`)
                    .join(" · ")}
                </TableCell>
                <TableCell className="px-4 text-muted-foreground">
                  {formatAgo(item.queuedAt)} by {item.triggeredBy}
                </TableCell>
                <TableCell className="px-4 font-mono text-muted-foreground">
                  {item.startedAt ? formatDuration(item.startedAt, item.finishedAt) : "—"}
                </TableCell>
              </TableRow>
            ))
          )}
        </TableBody>
      </Table>
      {data && (data.total > 0 || page > 1) && (
        <TablePagination
          page={page}
          pageSize={pageSize}
          total={data.total}
          noun="runs"
          onPageChange={(next) => setSearch({ page: next })}
          onPageSizeChange={(size) => setSearch({ pageSize: size, page: undefined })}
        />
      )}
    </div>
  )
}

function FileTab({ workspaceId, detail }: { workspaceId: string; detail: PipelineDetail }) {
  const [yaml, setYaml] = useState(detail.yaml)
  const update = useUpdatePipeline(workspaceId, detail.pipeline.id, {
    meta: { skipErrorToast: true },
  })
  const changed = yaml !== detail.yaml
  const last = detail.pipeline.lastRun

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <PipelineEditor
        workspaceId={workspaceId}
        value={yaml}
        onChange={(next) => {
          setYaml(next)
          update.reset()
        }}
        saveError={update.error ? getErrorMessage(update.error) : null}
      />
      <div className="flex items-center justify-end gap-2">
        {changed && last && isActive(last) && (
          <p className="mr-auto text-xs text-muted-foreground">
            Run #{last.number} keeps the file it started with.
          </p>
        )}
        <IconButton
          icon="undo"
          label="Discard changes"
          disabled={!changed || update.isPending}
          onClick={() => {
            setYaml(detail.yaml)
            update.reset()
          }}
        />
        <Button
          disabled={!changed || !yaml.trim() || update.isPending}
          onClick={() => update.mutate(yaml)}
        >
          {update.isPending && <Spinner data-icon="inline-start" />}
          Save
        </Button>
      </div>
    </div>
  )
}
