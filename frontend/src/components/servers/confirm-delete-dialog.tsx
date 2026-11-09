import { ConfirmDialog } from "@/components/shared/confirm-dialog"

/** Deleting a server: type its name to confirm (it also removes history and an unused credential). */
export function ConfirmDeleteDialog({
  open,
  onOpenChange,
  onConfirm,
  serverName,
  isDeleting,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  onConfirm: () => void
  serverName: string
  isDeleting: boolean
}) {
  return (
    <ConfirmDialog
      open={open}
      onOpenChange={onOpenChange}
      onConfirm={onConfirm}
      destructive
      title="Delete server"
      subtitle="This action cannot be undone."
      description={
        <>
          Delete <strong className="font-semibold text-foreground">{serverName}</strong>? TimeOps
          stops managing it and deletes its metrics history and its credential if no other server
          uses it. Nothing on the machine is changed.
        </>
      }
      confirmText={serverName}
      confirmLabel="Delete server"
      pendingLabel="Deleting…"
      isPending={isDeleting}
    />
  )
}
