import { toast } from "sonner"

import type { User } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import {
  useDeleteUser,
  useLockUser,
  useResetUserTwoFactor,
  useUnlockUser,
} from "@/hooks/api/use-user"

export type UserAction = "lock" | "unlock" | "resetTwoFactor" | "delete"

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
  resetTwoFactor: {
    title: "Reset two-factor authentication",
    description:
      "For someone who lost their phone and recovery codes. Make sure it is really them who asks: from now on their password alone signs them in, until they set it up again. They are signed out within 5 minutes and their terminals close. Their password does not change.",
    confirmLabel: "Reset two-factor",
    done: "can sign in without a code",
  },
  delete: {
    title: "Delete user",
    description:
      "They are signed out at once, and their roles and access tokens are deleted. This cannot be undone. The audit log keeps their name. If they are only away for a while, lock them instead.",
    confirmLabel: "Delete user",
    done: "deleted",
  },
} as const

/** Confirms locking, unlocking, resetting two-factor of or deleting a user. */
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
  const resetTwoFactor = useResetUserTwoFactor()
  const remove = useDeleteUser()
  const mutation = { lock, unlock, resetTwoFactor, delete: remove }[action]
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
