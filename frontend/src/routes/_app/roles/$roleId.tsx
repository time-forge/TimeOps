import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { toast } from "sonner"

import type { Role } from "@/@types/models"
import { RenameRoleDialog } from "@/components/roles/role-name-dialog"
import { EveryPermissionCard, RolePermissionsCard } from "@/components/roles/role-permissions"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { StickyTop } from "@/components/shared/sticky-top"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import {
  useDeleteRole,
  useGetRoleById,
  useGetRolePermissions,
  useUpdateRolePermissions,
} from "@/hooks/api/use-role"
import { requireSystemAdmin } from "@/lib/require-system-admin"
import { roleLabel } from "@/lib/workspace-role"

export const Route = createFileRoute("/_app/roles/$roleId")({
  beforeLoad: requireSystemAdmin,
  component: RolePage,
})

const usersLabel = (count: number) => (count === 1 ? "1 user" : `${count} users`)

/** One role: its permissions, and rename and delete unless it is a system role. System admins only. */
function RolePage() {
  const { roleId } = Route.useParams()
  const { data: role, isLoading, error } = useGetRoleById(roleId)
  if (!role)
    return (
      <div className="space-y-4 p-6">
        <Button variant="ghost" size="sm" render={<Link to="/roles" />}>
          <Icon name="back" data-icon="inline-start" />
          Roles
        </Button>
        <QueryState isLoading={isLoading} error={error} />
      </div>
    )
  return <RoleDetail key={role.id} role={role} />
}

function RoleDetail({ role }: { role: Role }) {
  const navigate = useNavigate()
  const permissions = useGetRolePermissions(role.id)
  const update = useUpdateRolePermissions(role.id)
  const remove = useDeleteRole(role.id)
  const [renaming, setRenaming] = useState(false)
  const [deleting, setDeleting] = useState(false)
  /** Ticks not saved yet. Dropped when the saved list is no longer the one they started from (someone else saved). */
  const [draft, setDraft] = useState<{ from: string; ticked: string[] } | null>(null)

  const saved = permissions.data?.permissions ?? []
  const savedKey = saved.join()
  const ticked = draft?.from === savedKey ? draft.ticked : saved
  const changed = ticked.length !== saved.length || ticked.some((p) => !saved.includes(p))

  const save = () =>
    update.mutate(
      { permissions: ticked },
      { onSuccess: () => toast.success(`Permissions of ${roleLabel(role.name)} saved`) }
    )

  return (
    <div className="flex flex-col gap-6 p-6">
      {/* Stays at the top while the permissions scroll: Save in reach. */}
      <StickyTop padding="detail" className="pb-2">
        <div className="rounded-xl border bg-card p-5">
          <div className="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
            <div className="min-w-0 space-y-1.5">
              <div className="flex flex-wrap items-center gap-3">
                <Button
                  variant="ghost"
                  size="icon-sm"
                  aria-label="Back to roles"
                  render={<Link to="/roles" />}
                >
                  <Icon name="back" />
                </Button>
                <h1 className="truncate text-page-title">{roleLabel(role.name)}</h1>
                {role.isSystem && <ToneBadge tone="muted">System</ToneBadge>}
                {changed && <ToneBadge tone="warning">Not saved</ToneBadge>}
              </div>
              <p className="pt-0.5 text-xs text-muted-foreground">
                {usersLabel(role.userCount)} · The same in every workspace
                {role.isSystem && " · A system role cannot be renamed or deleted"}
              </p>
            </div>

            <div className="flex shrink-0 flex-wrap items-center gap-2">
              {!role.holdsEveryPermission && (
                <Button disabled={!changed || update.isPending} onClick={save}>
                  {update.isPending && <Spinner data-icon="inline-start" />}
                  Save
                </Button>
              )}
              {changed && (
                <Button
                  variant="outline"
                  disabled={update.isPending}
                  onClick={() => setDraft(null)}
                >
                  <Icon name="undo" data-icon="inline-start" />
                  Reset
                </Button>
              )}
              {!role.isSystem && (
                <>
                  <Button variant="outline" onClick={() => setRenaming(true)}>
                    <Icon name="edit" data-icon="inline-start" />
                    Rename
                  </Button>
                  <Button
                    variant="outline"
                    className="text-destructive hover:border-destructive/30 hover:bg-destructive/10 hover:text-destructive"
                    onClick={() => setDeleting(true)}
                  >
                    <Icon name="delete" data-icon="inline-start" />
                    Delete
                  </Button>
                </>
              )}
            </div>
          </div>
        </div>
      </StickyTop>

      {role.holdsEveryPermission ? (
        <EveryPermissionCard role={role} />
      ) : permissions.data ? (
        <RolePermissionsCard
          available={permissions.data.available}
          ticked={ticked}
          disabled={update.isPending}
          onChange={(next) => setDraft({ from: savedKey, ticked: next })}
        />
      ) : (
        <QueryState isLoading={permissions.isLoading} error={permissions.error} />
      )}

      {renaming && <RenameRoleDialog role={role} onClose={() => setRenaming(false)} />}
      <ConfirmDialog
        open={deleting}
        onOpenChange={setDeleting}
        destructive
        title={`Delete ${role.name}`}
        description={
          role.userCount > 0
            ? `${usersLabel(role.userCount)} still have this role. Give them another one first, under Users.`
            : "Nobody has this role. Its permissions are deleted with it."
        }
        confirmLabel="Delete role"
        confirmText={role.name}
        isPending={remove.isPending}
        onConfirm={() =>
          remove.mutate(undefined, {
            onSuccess: () => {
              toast.success(`Role ${role.name} deleted`)
              void navigate({ to: "/roles" })
            },
          })
        }
      />
    </div>
  )
}
