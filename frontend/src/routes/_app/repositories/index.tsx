import { useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { GitBranch, Plus } from "lucide-react"
import { toast } from "sonner"

import type { SourceRepository } from "@/@types/models"
import { SourceRepositoryDialog } from "@/components/repositories/source-repository-dialog"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { IconButton } from "@/components/shared/icon-button"
import { ToneBadge } from "@/components/shared/status"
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
  useDeleteSourceRepository,
  useGetSourceRepositoryList,
  useTestSourceRepository,
} from "@/hooks/api/use-source-repository"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { errorKindLabel, shortSha } from "@/lib/source-repository"

export const Route = createFileRoute("/_app/repositories/")({
  component: RepositoriesPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 5

/**
 * Git repositories connected to the workspace (docs/api/source-repositories.md). The list is small and not paged.
 * "Test" resolves HEAD with the repository's credential and keeps the result on the row.
 */
function RepositoriesPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetSourceRepositoryList(workspaceId)
  const remove = useDeleteSourceRepository(workspaceId)
  const test = useTestSourceRepository(workspaceId)
  const [dialog, setDialog] = useState<{ repository: SourceRepository | null } | null>(null)
  const [deleting, setDeleting] = useState<SourceRepository | null>(null)
  const repositories = data ?? []

  const runTest = (repository: SourceRepository) =>
    test.mutate(
      { repositoryId: repository.id },
      {
        onSuccess: (result) =>
          result.ok
            ? toast.success(`${repository.name}: connected (${result.sha && shortSha(result.sha)})`)
            : toast.error(
                `${repository.name}: ${result.error ? errorKindLabel(result.error.kind) : "failed"}`,
                { description: result.error?.message }
              ),
      }
    )

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Repositories</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {data ? `${data.length} repositories` : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Git repositories TimeOps reads charts and manifests from. Public, or private with a
            credential.
          </p>
        </div>
        <Button onClick={() => setDialog({ repository: null })}>
          <Plus data-icon="inline-start" />
          Connect repository
        </Button>
      </div>

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard>
        <Table className="text-xs" containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
              <TableHead className="px-4">Name</TableHead>
              <TableHead className="px-4">URL</TableHead>
              <TableHead className="px-4">Credential</TableHead>
              <TableHead className="px-4">Last test</TableHead>
              <TableHead className="px-4 text-right">Actions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i} className="animate-pulse">
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <div className="h-4 w-20 rounded-md bg-muted" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : repositories.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <GitBranch className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No repositories yet</p>
                    <p className="text-xs">
                      Connect a GitHub, GitLab, Bitbucket or Azure DevOps repository to deploy
                      charts and manifests straight from Git.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              repositories.map((repository) => (
                <TableRow key={repository.id}>
                  <TableCell className="px-4 py-3">
                    <div className="font-mono font-semibold">{repository.name}</div>
                    {repository.description && (
                      <div className="max-w-64 truncate text-muted-foreground">
                        {repository.description}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className="max-w-80 truncate px-4 font-mono text-muted-foreground">
                    {repository.url}
                  </TableCell>
                  <TableCell className="px-4">
                    {repository.credentialName ? (
                      <ToneBadge tone="info">{repository.credentialName}</ToneBadge>
                    ) : (
                      <ToneBadge tone="muted">public</ToneBadge>
                    )}
                  </TableCell>
                  <TableCell className="px-4">
                    {repository.lastTestedAt == null ? (
                      <span className="text-muted-foreground">Never</span>
                    ) : repository.lastTestOk ? (
                      <div className="flex items-center gap-1.5">
                        <ToneBadge tone="success">ok</ToneBadge>
                        <span className="font-mono text-muted-foreground">
                          {repository.lastTestSha && shortSha(repository.lastTestSha)}
                        </span>
                        <span className="text-muted-foreground">
                          {formatAgo(repository.lastTestedAt)}
                        </span>
                      </div>
                    ) : (
                      <div
                        className="flex items-center gap-1.5"
                        title={repository.lastTestMessage ?? undefined}
                      >
                        <ToneBadge tone="danger">failed</ToneBadge>
                        <span className="text-muted-foreground">
                          {formatAgo(repository.lastTestedAt)}
                        </span>
                      </div>
                    )}
                  </TableCell>
                  <TableCell className="px-4 text-right">
                    <div className="flex justify-end gap-1">
                      <IconButton
                        icon="testConnection"
                        label={`Test ${repository.name}`}
                        disabled={test.isPending && test.variables?.repositoryId === repository.id}
                        onClick={() => runTest(repository)}
                      />
                      <IconButton
                        icon="edit"
                        label={`Edit ${repository.name}`}
                        onClick={() => setDialog({ repository })}
                      />
                      <IconButton
                        icon="delete"
                        label={`Delete ${repository.name}`}
                        tone="danger"
                        onClick={() => setDeleting(repository)}
                      />
                    </div>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {dialog && (
        <SourceRepositoryDialog
          key={dialog.repository?.id ?? "new"}
          open
          repository={dialog.repository}
          onOpenChange={(open) => !open && setDialog(null)}
          workspaceId={workspaceId}
        />
      )}
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title={`Delete ${deleting?.name ?? ""}`}
        description="TimeOps forgets this repository and removes its local cache. Its credential stays in the library. The repository itself is not touched."
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        confirmText={deleting?.name}
        isPending={remove.isPending}
        onConfirm={() =>
          deleting &&
          remove.mutate(deleting.id, {
            onSuccess: () => {
              toast.success(`Repository ${deleting.name} deleted`)
              setDeleting(null)
            },
          })
        }
      />
    </ListPage>
  )
}
