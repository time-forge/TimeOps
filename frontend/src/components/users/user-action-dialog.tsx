import { toast } from "sonner"

import type { User } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { useDeleteUser, useLockUser, useUnlockUser } from "@/hooks/api/use-user"

export type UserAction = "lock" | "unlock" | "delete"

const TEXTS = {
  lock: {
    title: "Lock user",
    description:
      "They are signed out at once, their access tokens stop working and their terminals close. Runs already started go on. Their roles and tokens are kept for when you unlock them.",
    confirmLabel: "Lock user",
    done: "locked",
  },
  unlock: {
    title: "Unlock user",
    description:
      "They can sign in again with the same password and roles, and their access tokens work again.",
    confirmLabel: "Unlock user",
    done: "unlocked",
  },
  delete: {
    title: "Delete user",
    description:
      "They are signed out at once, and their roles and access tokens are deleted. This cannot be undone. The audit log keeps their name. If they are only away for a while, lock them instead.",
    confirmLabel: "Delete user",
    done: "deleted",
  },
} as const

/** Confirms locking, unlocking or deleting a user. */
export function UserActionDialog({
  user,
  action,
  onClose,
}: {
  user: User
  action: UserAction
  onClose: () => void
}) {
  const lock = useLockUser()
  const unlock = useUnlockUser()
  const remove = useDeleteUser()
  const mutation = { lock, unlock, delete: remove }[action]
  const text = TEXTS[action]

  return (
    <ConfirmDialog
      open
      onOpenChange={(next) => !next && onClose()}
      title={text.title}
      subtitle={user.email}
      description={text.description}
      confirmLabel={text.confirmLabel}
      destructive={action !== "unlock"}
      confirmText={action === "delete" ? user.email : undefined}
      isPending={mutation.isPending}
      onConfirm={() =>
        mutation.mutate(user.id, {
          onSuccess: () => {
            toast.success(`${user.email} ${text.done}`)
            onClose()
          },
        })
      }
    />
  )
}
