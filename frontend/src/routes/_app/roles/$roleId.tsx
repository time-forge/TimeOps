import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { toast } from "sonner"

import { RenameRoleDialog } from "@/components/roles/role-name-dialog"
import { RolePermissions } from "@/components/roles/role-permissions"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Icon } from "@/components/shared/icons"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { useDeleteRole, useGetRoleById } from "@/hooks/api/use-role"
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
  const navigate = useNavigate()
  const { data: role, isLoading, error } = useGetRoleById(roleId)
  const remove = useDeleteRole(roleId)
  const [renaming, setRenaming] = useState(false)
  const [deleting, setDeleting] = useState(false)

  return (
    <div className="space-y-5 p-6">
      <Link
        to="/roles"
        className="flex w-fit items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
      >
        <Icon name="back" className="size-3.5" />
        Roles
      </Link>
      {!role ? (
        <QueryState isLoading={isLoading} error={error} />
      ) : (
        <>
          <PageHeader
            title={roleLabel(role.name)}
            meta={role.isSystem && <ToneBadge tone="muted">System</ToneBadge>}
            description={`${usersLabel(role.userCount)}. The same in every workspace.${
              role.isSystem ? " A system role cannot be renamed or deleted." : ""
            }`}
            actions={
              !role.isSystem && (
                <>
                  <Button variant="outline" onClick={() => setRenaming(true)}>
                    <Icon name="edit" data-icon="inline-start" />
                    Rename
                  </Button>
                  <Button variant="destructive" onClick={() => setDeleting(true)}>
                    <Icon name="delete" data-icon="inline-start" />
                    Delete
                  </Button>
                </>
              )
            }
          />
          <RolePermissions key={role.id} role={role} />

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
        </>
      )}
    </div>
  )
}
