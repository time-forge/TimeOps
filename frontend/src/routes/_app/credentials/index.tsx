import { useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { LockKeyhole, Plus } from "lucide-react"
import { toast } from "sonner"

import type { Credential } from "@/@types/models"
import { CredentialDialog } from "@/components/credentials/credential-dialog"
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
import { useDeleteCredential, useGetCredentialList } from "@/hooks/api/use-credential"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { CREDENTIAL_KIND_LABEL, CREDENTIAL_USAGE_LABEL } from "@/lib/credential"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/credentials/")({
  component: CredentialsPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 5

/**
 * The workspace credential library (docs/api/credentials.md): SSH keys, usernames and passwords, tokens that servers
 * and Git repositories pick. The list is small and not paged. Secrets are write-only; the TimeOps key is read only.
 */
function CredentialsPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetCredentialList(workspaceId)
  const remove = useDeleteCredential(workspaceId)
  const [dialog, setDialog] = useState<{ credential: Credential | null } | null>(null)
  const [deleting, setDeleting] = useState<Credential | null>(null)
  const credentials = data ?? []

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Credentials</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {data ? `${data.length} credentials` : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Logins that servers and Git repositories pick by name. Stored encrypted, never shown
            again.
          </p>
        </div>
        <Button onClick={() => setDialog({ credential: null })}>
          <Plus data-icon="inline-start" />
          New credential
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
              <TableHead className="px-4">Kind</TableHead>
              <TableHead className="px-4">Used by</TableHead>
              <TableHead className="px-4">Updated</TableHead>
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
            ) : credentials.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <LockKeyhole className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No credentials yet</p>
                    <p className="text-xs">
                      Save an SSH key, a password or a Git token once, then pick it on any server or
                      repository.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              credentials.map((credential) => (
                <TableRow key={credential.id}>
                  <TableCell className="px-4 py-3">
                    <div className="flex items-center gap-1.5">
                      <span className="font-mono font-semibold">{credential.name}</span>
                      {credential.isWorkspaceKey && <ToneBadge tone="muted">managed</ToneBadge>}
                    </div>
                    {(credential.description || credential.keyFingerprint) && (
                      <div className="max-w-72 truncate text-muted-foreground">
                        {credential.description ?? credential.keyFingerprint}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className="px-4">
                    <ToneBadge tone="info">{CREDENTIAL_KIND_LABEL[credential.kind]}</ToneBadge>
                    {credential.username && (
                      <span className="ml-1.5 font-mono text-muted-foreground">
                        {credential.username}
                      </span>
                    )}
                  </TableCell>
                  <TableCell className="max-w-72 px-4">
                    {credential.usedBy.length === 0 ? (
                      <span className="text-muted-foreground">Not used</span>
                    ) : (
                      <div
                        className="truncate"
                        title={credential.usedBy
                          .map((u) => `${CREDENTIAL_USAGE_LABEL[u.type]} ${u.name}`)
                          .join(", ")}
                      >
                        {credential.usedBy.map((u) => u.name).join(", ")}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {formatAgo(credential.updatedAt ?? credential.createdAt)}
                  </TableCell>
                  <TableCell className="px-4 text-right">
                    {!credential.isWorkspaceKey && (
                      <div className="flex justify-end gap-1">
                        <IconButton
                          icon="edit"
                          label={`Edit ${credential.name}`}
                          onClick={() => setDialog({ credential })}
                        />
                        <IconButton
                          icon="delete"
                          label={
                            credential.usedBy.length > 0
                              ? `${credential.name} is in use`
                              : `Delete ${credential.name}`
                          }
                          tone="danger"
                          disabled={credential.usedBy.length > 0}
                          onClick={() => setDeleting(credential)}
                        />
                      </div>
                    )}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {dialog && (
        <CredentialDialog
          key={dialog.credential?.id ?? "new"}
          open
          credential={dialog.credential}
          onOpenChange={(open) => !open && setDialog(null)}
          workspaceId={workspaceId}
        />
      )}
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title={`Delete ${deleting?.name ?? ""}`}
        description="TimeOps forgets this credential and its secret. Servers and repositories cannot use it any more."
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        confirmText={deleting?.name}
        isPending={remove.isPending}
        onConfirm={() =>
          deleting &&
          remove.mutate(deleting.id, {
            onSuccess: () => {
              toast.success(`Credential ${deleting.name} deleted`)
              setDeleting(null)
            },
          })
        }
      />
    </ListPage>
  )
}
