import { useState } from "react"
import { createFileRoute, redirect } from "@tanstack/react-router"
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
import { Button } from "@/components/ui/button"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { isSystemAdmin, meQuery, useGetMe } from "@/hooks/api/use-auth"
import { useGetUserList } from "@/hooks/api/use-user"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { WORKSPACE_ADMIN_ROLE, workspaceRoleLabel } from "@/lib/workspace-role"

export const Route = createFileRoute("/_app/users/")({
  // The Api refuses everyone else; this only avoids a page that could show nothing but that error.
  beforeLoad: async ({ context: { queryClient } }) => {
    if (!isSystemAdmin(await queryClient.ensureQueryData(meQuery))) throw redirect({ to: "/" })
  },
  component: UsersPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 4

/** Who can sign in, and with which roles (docs/api/users.md). System admins only; the list is small and not paged. */
function UsersPage() {
  const { data, isLoading, error } = useGetUserList()
  const me = useGetMe()
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<User | null>(null)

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
                    </div>
                  </TableCell>
                  <TableCell className="px-4 whitespace-normal">
                    <UserRoles user={user} />
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {formatAgo(user.createdAt)}
                  </TableCell>
                  <TableCell className="px-4 text-right">
                    {/* Nobody changes their own role (the Api refuses it), so a system admin always remains. */}
                    {me.data && user.id !== me.data.id && (
                      <IconButton
                        icon="edit"
                        label={`Change role of ${user.email}`}
                        onClick={() => setEditing(user)}
                      />
                    )}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <CreateUserDialog open={creating} onOpenChange={setCreating} />
      {editing && (
        <EditUserRolesDialog key={editing.id} user={editing} onClose={() => setEditing(null)} />
      )}
    </ListPage>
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
          {w.name}: {workspaceRoleLabel(w.role)}
        </ToneBadge>
      ))}
    </div>
  )
}
