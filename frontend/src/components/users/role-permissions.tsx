import { useState, type FormEvent } from "react"
import { toast } from "sonner"

import type { RolePermissions as RolePermissionsModel } from "@/@types/models"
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
import { useGetRolePermissions, useUpdateRolePermissions } from "@/hooks/api/use-role-permission"
import { permissionGroups, type PermissionInfo } from "@/lib/permissions"

/** Users → Roles: system admins tick what the role User may do (docs/api/permissions.md). */
export function RolePermissions() {
  const { data, isLoading, error } = useGetRolePermissions()

  return (
    <div className="-mx-6 flex flex-col gap-4 px-6 pb-6 md:min-h-0 md:flex-1 md:overflow-y-auto">
      <Card className="shrink-0">
        <CardHeader>
          <CardTitle>Admin and System admin</CardTitle>
          <CardDescription>
            Hold every permission; this cannot be changed. A system admin also manages users,
            workspaces and the installation.
          </CardDescription>
        </CardHeader>
      </Card>
      {data ? (
        // Starts again from what is saved, also when another system admin saved meanwhile.
        <UserRoleForm key={data.permissions.join()} saved={data} />
      ) : (
        <QueryState isLoading={isLoading} error={error} />
      )}
    </div>
  )
}

function UserRoleForm({ saved }: { saved: RolePermissionsModel }) {
  const update = useUpdateRolePermissions()
  const [ticked, setTicked] = useState(saved.permissions)
  const pending = update.isPending
  const changed =
    ticked.length !== saved.permissions.length || ticked.some((p) => !saved.permissions.includes(p))

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    update.mutate(
      { permissions: ticked },
      { onSuccess: () => toast.success("Permissions of User saved") }
    )
  }

  return (
    <Card className="shrink-0 overflow-visible">
      <CardHeader>
        <CardTitle>User</CardTitle>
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
