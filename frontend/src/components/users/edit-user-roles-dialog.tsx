import { useState, type FormEvent } from "react"
import { toast } from "sonner"

import type { User } from "@/@types/models"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { FieldGroup, FieldSet } from "@/components/ui/field"
import { Spinner } from "@/components/ui/spinner"
import { UserRoleFields } from "@/components/users/user-role-fields"
import { useGetRoleList } from "@/hooks/api/use-role"
import { useUpdateUserRoles } from "@/hooks/api/use-user"
import { useGetWorkspaceList } from "@/hooks/use-workspace-id"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { hasMixedRoles, roleChoiceOf, toRolesRequest } from "@/lib/user-role"
import { roleLabel } from "@/lib/workspace-role"

/** Changes a user's role. Mounted per user, so it always starts from the roles the user has. */
export function EditUserRolesDialog({ user, onClose }: { user: User; onClose: () => void }) {
  const update = useUpdateUserRoles({ meta: { skipErrorToast: true } })
  const roles = useGetRoleList()
  const workspaces = useGetWorkspaceList()
  const [choice, setChoice] = useState(() => roleChoiceOf(user))
  const [roleError, setRoleError] = useState<string | null>(null)
  const pending = update.isPending

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    const { request, error } = toRolesRequest(
      choice,
      (workspaces.data ?? []).map((w) => w.id)
    )
    if (!request) {
      setRoleError(error)
      return
    }
    update.mutate(
      { userId: user.id, request },
      {
        onSuccess: () => {
          toast.success(`Role of ${user.email} changed`)
          onClose()
        },
      }
    )
  }

  return (
    <Dialog open onOpenChange={(next) => !next && !pending && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Change role</DialogTitle>
          <DialogDescription>{user.email}. The change counts at once.</DialogDescription>
        </DialogHeader>
        {update.error && (
          <ErrorBanner
            code={getErrorCode(update.error) ?? null}
            message={getErrorMessage(update.error)}
          />
        )}
        <form onSubmit={onSubmit}>
          <FieldSet disabled={pending}>
            <FieldGroup className="gap-5">
              {hasMixedRoles(user) && (
                <p className="text-xs text-muted-foreground">
                  This user has different roles now:{" "}
                  {user.workspaces.map((w) => `${w.name}: ${roleLabel(w.role)}`).join(", ")}. Saving
                  gives the role below in every ticked workspace.
                </p>
              )}
              <UserRoleFields
                value={choice}
                onChange={(next) => {
                  setChoice(next)
                  setRoleError(null)
                }}
                error={roleError}
                roles={roles}
                workspaces={workspaces}
              />
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" disabled={pending} onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending || !workspaces.data || !roles.data}>
              {pending && <Spinner data-icon="inline-start" />}
              Save
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
