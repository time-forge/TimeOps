import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Plus } from "lucide-react"

import { CreateRoleDialog } from "@/components/roles/create-role-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { ErrorBanner } from "@/components/shared/error-banner"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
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
import { useGetRoleList } from "@/hooks/api/use-role"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { requireSystemAdmin } from "@/lib/require-system-admin"
import { roleLabel } from "@/lib/workspace-role"

export const Route = createFileRoute("/_app/roles/")({
  beforeLoad: requireSystemAdmin,
  component: RolesPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 3

/** The roles of the installation (docs/api/permissions.md), small and not paged. System admins only. */
function RolesPage() {
  const navigate = useNavigate()
  const { data, isLoading, error } = useGetRoleList()
  const [creating, setCreating] = useState(false)

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Roles"
        meta={<PageCount>{data ? `${data.length} roles` : "…"}</PageCount>}
        description="What people may do in their workspaces. Open a role to choose its permissions."
        actions={
          <Button onClick={() => setCreating(true)}>
            <Plus data-icon="inline-start" />
            New role
          </Button>
        }
      />

      {error && <ErrorBanner code={getErrorCode(error) ?? null} message={getErrorMessage(error)} />}

      <DataListCard>
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead className="px-4">Role</TableHead>
              <TableHead className="px-4">Permissions</TableHead>
              <TableHead className="px-4">Users</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading ? (
              <LoadingSkeleton
                type="table"
                columns={COLUMNS}
                rows={SKELETON_ROWS}
                cellClassName="px-4"
              />
            ) : (
              data?.map((role) => (
                <TableRow key={role.id}>
                  <TableCell className="px-4 py-3">
                    <div className="flex items-center gap-1.5">
                      <Link
                        to="/roles/$roleId"
                        params={{ roleId: role.id }}
                        className="font-semibold hover:underline"
                      >
                        {roleLabel(role.name)}
                      </Link>
                      {role.isSystem && <ToneBadge tone="muted">System</ToneBadge>}
                    </div>
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {role.holdsEveryPermission ? "Every permission" : "Selected ones"}
                  </TableCell>
                  <TableCell className="px-4">{role.userCount}</TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {creating && (
        <CreateRoleDialog
          onClose={() => setCreating(false)}
          onCreated={(role) => void navigate({ to: "/roles/$roleId", params: { roleId: role.id } })}
        />
      )}
    </ListPage>
  )
}
