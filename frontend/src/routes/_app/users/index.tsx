import { useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { Plus } from "lucide-react"

import type { User } from "@/@types/models"
import { ErrorBanner } from "@/components/shared/error-banner"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { IconButton } from "@/components/shared/icon-button"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
import { ToneBadge } from "@/components/shared/status"
import { CreateUserDialog } from "@/components/users/create-user-dialog"
import { EditUserRolesDialog } from "@/components/users/edit-user-roles-dialog"
import { UserActionDialog, type UserAction } from "@/components/users/user-action-dialog"
import { Button } from "@/components/ui/button"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetMe } from "@/hooks/api/use-auth"
import { useGetUserList } from "@/hooks/api/use-user"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { requireSystemAdmin } from "@/lib/require-system-admin"
import { WORKSPACE_ADMIN_ROLE, roleLabel } from "@/lib/workspace-role"

export const Route = createFileRoute("/_app/users/")({
  beforeLoad: requireSystemAdmin,
  component: UsersPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 4

/** Who can sign in, and with which roles (docs/api/users.md). System admins only. */
function UsersPage() {
  const { data } = useGetUserList()
  const [creating, setCreating] = useState(false)

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Users"
        meta={<PageCount>{data ? `${data.length} users` : "…"}</PageCount>}
        description="People who can sign in to this TimeOps, and their role in each workspace."
        actions={
          <Button onClick={() => setCreating(true)}>
            <Plus data-icon="inline-start" />
            New user
          </Button>
        }
      />

      <UserList />
      <CreateUserDialog open={creating} onOpenChange={setCreating} />
    </ListPage>
  )
}

/** The list is small and not paged. */
function UserList() {
  const { data, isLoading, error } = useGetUserList()
  const me = useGetMe()
  const [editing, setEditing] = useState<User | null>(null)
  const [confirming, setConfirming] = useState<{ user: User; action: UserAction } | null>(null)

  return (
    <>
      {error && <ErrorBanner code={getErrorCode(error) ?? null} message={getErrorMessage(error)} />}

      <DataListCard>
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead className="px-4">Email</TableHead>
              <TableHead className="px-4">Roles</TableHead>
              <TableHead className="px-4">Created</TableHead>
              <TableHead className="px-4 text-right">Actions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading ? (
              <LoadingSkeleton
                type="table"
                columns={COLUMNS}
                rows={SKELETON_ROWS}
                cellClassName="px-4"
                actions
              />
            ) : (
              data?.map((user) => (
                <TableRow key={user.id}>
                  <TableCell className="px-4 py-3">
                    <div className="flex items-center gap-1.5">
                      <span className="font-semibold">{user.email}</span>
                      {user.id === me.data?.id && <ToneBadge tone="muted">you</ToneBadge>}
                      {user.twoFactorEnabled && (
                        <span title="Two-factor authentication is on">
                          <ToneBadge tone="success">2FA</ToneBadge>
                        </span>
                      )}
                      {user.lockedAt && (
                        <span title={`Locked ${formatAgo(user.lockedAt)}`}>
                          <ToneBadge tone="danger">Locked</ToneBadge>
                        </span>
                      )}
                    </div>
                  </TableCell>
                  <TableCell className="px-4 whitespace-normal">
                    <UserRoles user={user} />
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {formatAgo(user.createdAt)}
                  </TableCell>
                  <TableCell className="px-4 text-right">
                    {/* Nobody changes, locks or deletes themselves (the Api refuses it), so a system admin remains. */}
                    {me.data && user.id !== me.data.id && (
                      <div className="flex justify-end gap-1">
                        <IconButton
                          icon="edit"
                          label={`Change role of ${user.email}`}
                          onClick={() => setEditing(user)}
                        />
                        <IconButton
                          icon={user.lockedAt ? "unlock" : "lock"}
                          label={`${user.lockedAt ? "Unlock" : "Lock"} ${user.email}`}
                          onClick={() =>
                            setConfirming({ user, action: user.lockedAt ? "unlock" : "lock" })
                          }
                        />
                        {user.twoFactorEnabled && (
                          <IconButton
                            icon="resetTwoFactor"
                            label={`Reset two-factor of ${user.email}`}
                            onClick={() => setConfirming({ user, action: "resetTwoFactor" })}
                          />
                        )}
                        <IconButton
                          icon="delete"
                          tone="danger"
                          label={`Delete ${user.email}`}
                          onClick={() => setConfirming({ user, action: "delete" })}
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

      {editing && (
        <EditUserRolesDialog key={editing.id} user={editing} onClose={() => setEditing(null)} />
      )}
      {confirming && <UserActionDialog {...confirming} onClose={() => setConfirming(null)} />}
    </>
  )
}

function UserRoles({ user }: { user: User }) {
  if (user.isSystemAdmin) return <ToneBadge tone="warning">System admin</ToneBadge>
  if (user.workspaces.length === 0)
    return <span className="text-muted-foreground">No workspace</span>
  return (
    <div className="flex flex-wrap gap-1">
      {user.workspaces.map((w) => (
        <ToneBadge key={w.workspaceId} tone={w.role === WORKSPACE_ADMIN_ROLE ? "info" : "muted"}>
          {w.name}: {roleLabel(w.role)}
        </ToneBadge>
      ))}
    </div>
  )
}
