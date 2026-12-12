import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Hammer } from "lucide-react"
import { z } from "zod"

import type { RunStatus } from "@/@types/models"
import { NewBuildDialog } from "@/components/builds/new-build-dialog"
import { Icon } from "@/components/shared/icons"
import { DataListCard, ListPage, TablePagination } from "@/components/shared/data-list"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetBuildList } from "@/hooks/api/use-build"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, STICKY_HEADER, isPageSize } from "@/lib/data-list"
import { formatAgo, formatDuration } from "@/lib/format"

const STATUSES = [
  "queued",
  "running",
  "succeeded",
  "failed",
  "cancelled",
  "interrupted",
] as const satisfies readonly RunStatus[]
const ALL = "all"
const COLUMNS = 6
const SKELETON_ROWS = 6

const capitalize = (text: string) => text.charAt(0).toUpperCase() + text.slice(1)

/** Status filter and page live in the URL (`?status=&page=&pageSize=`); the Api filters and pages. */
const searchSchema = z.object({
  status: z.enum(STATUSES).optional().catch(undefined),
  page: z.coerce.number().int().min(1).max(MAX_PAGE).optional().catch(undefined),
  pageSize: z.coerce.number().int().refine(isPageSize).optional().catch(undefined),
})

export const Route = createFileRoute("/_app/builds/")({
  validateSearch: searchSchema,
  component: BuildsPage,
})

const statusItems = [
  { value: ALL, label: "All statuses" },
  ...STATUSES.map((status) => ({ value: status, label: capitalize(status) })),
]

/** Builds of the workspace, newest first (docs/user-guide/builds.md). A build opens its own page with the live log. */
function BuildsPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const search = Route.useSearch()
  const page = search.page ?? 1
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const { data, isLoading, error } = useGetBuildList(workspaceId, {
    page,
    pageSize,
    status: search.status,
  })
  const [creating, setCreating] = useState(false)
  const builds = data?.items ?? []

  const setSearch = (next: Partial<z.infer<typeof searchSchema>>, resetPage = true) =>
    void navigate({
      to: ".",
      search: (prev) => ({ ...prev, ...next, ...(resetPage ? { page: undefined } : {}) }),
      replace: true,
    })

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Builds"
        meta={<PageCount>{data ? `${data.total} builds` : "…"}</PageCount>}
        description="Images built from a Dockerfile with BuildKit on a Docker host."
        actions={
          <Button onClick={() => setCreating(true)}>
            <Icon name="add" data-icon="inline-start" />
            New build
          </Button>
        }
        toolbar={
          <Select
            items={statusItems}
            value={search.status ?? ALL}
            onValueChange={(value) =>
              setSearch({ status: value && value !== ALL ? (value as RunStatus) : undefined })
            }
          >
            <SelectTrigger className="w-44">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {statusItems.map((item) => (
                <SelectItem key={item.value} value={item.value}>
                  {item.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        }
      />

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard
        footer={
          data &&
          (data.total > 0 || page > 1) && (
            <TablePagination
              page={page}
              pageSize={pageSize}
              total={data.total}
              noun="builds"
              onPageChange={(next) => setSearch({ page: next }, false)}
              onPageSizeChange={(size) => setSearch({ pageSize: size })}
            />
          )
        }
      >
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead className="px-4">Image</TableHead>
              <TableHead className="px-4">Source</TableHead>
              <TableHead className="px-4">Docker host</TableHead>
              <TableHead className="px-4">Status</TableHead>
              <TableHead className="px-4">Queued</TableHead>
              <TableHead className="px-4">Duration</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              <LoadingSkeleton
                type="table"
                columns={COLUMNS}
                rows={SKELETON_ROWS}
                cellClassName="px-4"
              />
            ) : builds.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Hammer className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {search.status ? "No builds match" : "No builds yet"}
                    </p>
                    <p className="text-xs">
                      Start a build from a connected repository on one of your Docker hosts.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              builds.map((build) => (
                <TableRow key={build.id}>
                  <TableCell className="px-4 py-3">
                    <Link
                      to="/builds/$runId"
                      params={{ runId: build.id }}
                      className="font-mono font-semibold hover:underline"
                    >
                      {build.image ?? build.imageName}
                    </Link>
                  </TableCell>
                  <TableCell className="max-w-72 truncate px-4 font-mono text-subtle-foreground">
                    {build.sourceKind === "repository"
                      ? `${build.repositoryName ?? "?"}@${build.revision ?? "HEAD"}`
                      : build.sourcePath}
                  </TableCell>
                  <TableCell className="px-4">{build.dockerHostName}</TableCell>
                  <TableCell className="px-4">
                    <RunStatusBadge status={build.status} />
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {formatAgo(build.queuedAt)}
                  </TableCell>
                  <TableCell className="px-4 font-mono text-muted-foreground">
                    {build.startedAt ? formatDuration(build.startedAt, build.finishedAt) : "—"}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {creating && (
        <NewBuildDialog
          open
          onOpenChange={setCreating}
          workspaceId={workspaceId}
          onStarted={(build) =>
            void navigate({ to: "/builds/$runId", params: { runId: build.id } })
          }
        />
      )}
    </ListPage>
  )
}
