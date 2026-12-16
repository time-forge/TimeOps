import { useState, type FormEvent } from "react"
import { toast } from "sonner"

import type { Role, RolePermissions as RolePermissionsModel } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Checkbox } from "@/components/ui/checkbox"
import {
  Field,
  FieldContent,
  FieldDescription,
  FieldLabel,
  FieldLegend,
  FieldSet,
} from "@/components/ui/field"
import { Spinner } from "@/components/ui/spinner"
import { useGetRolePermissions, useUpdateRolePermissions } from "@/hooks/api/use-role"
import { permissionGroups, type PermissionInfo } from "@/lib/permissions"
import { roleLabel } from "@/lib/workspace-role"

/** What a role may do, ticked by system admins (docs/api/permissions.md); the admin roles only say that they hold all. */
export function RolePermissions({ role }: { role: Role }) {
  if (role.holdsEveryPermission)
    return (
      <Card className="shrink-0">
        <CardHeader>
          <CardTitle>Permissions</CardTitle>
          <CardDescription>
            Holds every permission; this cannot be changed.
            {!role.isWorkspaceRole &&
              " Also manages users, roles, workspaces and the installation."}
          </CardDescription>
        </CardHeader>
      </Card>
    )
  return <EditableRolePermissions role={role} />
}

function EditableRolePermissions({ role }: { role: Role }) {
  const { data, isLoading, error } = useGetRolePermissions(role.id)
  if (!data) return <QueryState isLoading={isLoading} error={error} />
  // Starts again from what is saved, also when another system admin saved meanwhile.
  return <PermissionsForm key={data.permissions.join()} role={role} saved={data} />
}

function PermissionsForm({ role, saved }: { role: Role; saved: RolePermissionsModel }) {
  const update = useUpdateRolePermissions(role.id)
  const [ticked, setTicked] = useState(saved.permissions)
  const pending = update.isPending
  const changed =
    ticked.length !== saved.permissions.length || ticked.some((p) => !saved.permissions.includes(p))

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    update.mutate(
      { permissions: ticked },
      { onSuccess: () => toast.success(`Permissions of ${roleLabel(role.name)} saved`) }
    )
  }

  return (
    <Card className="shrink-0 overflow-visible">
      <CardHeader>
        <CardTitle>Permissions</CardTitle>
        <CardDescription>
          The same in every workspace, and counts at once. Everyone with a role in a workspace can
          see what is in it, compose files, YAML and logs included, whatever is ticked here.
        </CardDescription>
      </CardHeader>
      <CardContent>
        <form onSubmit={onSubmit}>
          <FieldSet disabled={pending} className="gap-6">
            {permissionGroups(saved.available).map((group) => (
              <FieldSet key={group.title} className="gap-3">
                <FieldLegend variant="label">{group.title}</FieldLegend>
                {group.permissions.map((permission) => (
                  <PermissionField
                    key={permission.value}
                    permission={permission}
                    checked={ticked.includes(permission.value)}
                    disabled={pending}
                    onChange={(on) => {
                      const others = ticked.filter((p) => p !== permission.value)
                      setTicked(on ? [...others, permission.value] : others)
                    }}
                  />
                ))}
              </FieldSet>
            ))}
          </FieldSet>
          <div className="sticky bottom-0 mt-6 flex items-center justify-end gap-2 border-t bg-card pt-4">
            {changed && (
              <Button
                type="button"
                variant="outline"
                disabled={pending}
                onClick={() => setTicked(saved.permissions)}
              >
                Reset
              </Button>
            )}
            <Button type="submit" disabled={pending || !changed}>
              {pending && <Spinner data-icon="inline-start" />}
              Save
            </Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}

function PermissionField({
  permission,
  checked,
  disabled,
  onChange,
}: {
  permission: PermissionInfo
  checked: boolean
  disabled: boolean
  onChange: (checked: boolean) => void
}) {
  const id = `permission-${permission.value}`
  return (
    <Field orientation="horizontal">
      <Checkbox
        id={id}
        checked={checked}
        disabled={disabled}
        aria-describedby={`${id}-description`}
        onCheckedChange={(on) => onChange(on === true)}
      />
      <FieldContent>
        <FieldLabel htmlFor={id}>{permission.label}</FieldLabel>
        <div id={`${id}-description`} className="space-y-0.5">
          <FieldDescription className="text-xs">{permission.description}</FieldDescription>
          {permission.warning && (
            <p className="flex items-start gap-1 text-xs text-warning">
              <Icon name="warning" className="mt-0.5 size-3 shrink-0" />
              {permission.warning}
            </p>
          )}
        </div>
      </FieldContent>
    </Field>
  )
}
