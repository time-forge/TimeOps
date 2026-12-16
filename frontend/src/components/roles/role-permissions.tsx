import type { Role, RolePermissions as RolePermissionsModel } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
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
import { permissionGroups, type PermissionInfo } from "@/lib/permissions"

/** An admin role: nothing to tick. */
export function EveryPermissionCard({ role }: { role: Role }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>Permissions</CardTitle>
        <CardDescription>
          Holds every permission; this cannot be changed.
          {!role.isWorkspaceRole && " Also manages users, roles, workspaces and the installation."}
        </CardDescription>
      </CardHeader>
    </Card>
  )
}

/** What a role may do, ticked by system admins (docs/api/permissions.md). Save is in the page's header. */
export function RolePermissionsCard({
  available,
  ticked,
  disabled,
  onChange,
}: {
  available: RolePermissionsModel["available"]
  ticked: string[]
  disabled: boolean
  onChange: (ticked: string[]) => void
}) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>Permissions</CardTitle>
        <CardDescription>
          The same in every workspace, and counts at once. Everyone with a role in a workspace can
          see what is in it, compose files, YAML and logs included, whatever is ticked here.
        </CardDescription>
      </CardHeader>
      <CardContent>
        <FieldSet disabled={disabled} className="gap-6">
          {permissionGroups(available).map((group) => (
            <FieldSet key={group.title} className="gap-3">
              <FieldLegend variant="label">{group.title}</FieldLegend>
              {group.permissions.map((permission) => (
                <PermissionField
                  key={permission.value}
                  permission={permission}
                  checked={ticked.includes(permission.value)}
                  disabled={disabled}
                  onChange={(on) => {
                    const others = ticked.filter((p) => p !== permission.value)
                    onChange(on ? [...others, permission.value] : others)
                  }}
                />
              ))}
            </FieldSet>
          ))}
        </FieldSet>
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
