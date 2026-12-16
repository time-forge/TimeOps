import type { Role, Workspace } from "@/@types/models"
import { QueryState } from "@/components/shared/query-state"
import { Checkbox } from "@/components/ui/checkbox"
import {
  Field,
  FieldDescription,
  FieldError,
  FieldLabel,
  FieldLegend,
  FieldSet,
} from "@/components/ui/field"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { getErrorMessage } from "@/lib/api-response"
import { SYSTEM_ADMIN_OPTION, userRoleOptions, type UserRoleChoice } from "@/lib/user-role"

/** One role select for new and existing users; workspaces to tick only when there are several. */
export function UserRoleFields({
  value,
  onChange,
  error,
  roles,
  workspaces,
}: {
  value: UserRoleChoice
  onChange: (value: UserRoleChoice) => void
  error: string | null
  roles: { data?: Role[]; error: unknown }
  workspaces: { data?: Workspace[]; isLoading: boolean; error: unknown }
}) {
  const list = workspaces.data ?? []
  const options = userRoleOptions(roles.data ?? [])
  const choosesWorkspaces = value.role !== SYSTEM_ADMIN_OPTION && list.length !== 1

  // A missing role is said under the role, a missing workspace under the workspaces.
  const roleError = value.role && choosesWorkspaces ? null : error
  const workspaceError = roleError ? null : error

  return (
    <>
      <Field data-invalid={Boolean(roleError)}>
        <FieldLabel>Role</FieldLabel>
        <Select
          items={options}
          value={value.role || null}
          onValueChange={(role) => role && onChange({ ...value, role })}
        >
          <SelectTrigger className="w-full" aria-label="Role">
            <SelectValue placeholder="Choose a role" />
          </SelectTrigger>
          <SelectContent>
            {options.map((option) => (
              <SelectItem key={option.value} value={option.value}>
                {option.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <FieldDescription className="text-xs">
          {options.find((option) => option.value === value.role)?.description}
        </FieldDescription>
        {Boolean(roles.error) && (
          <FieldError>The roles could not be read: {getErrorMessage(roles.error)}</FieldError>
        )}
        {roleError && <FieldError>{roleError}</FieldError>}
      </Field>

      {choosesWorkspaces && (
        <FieldSet data-invalid={Boolean(workspaceError)}>
          <FieldLegend variant="label">Workspaces</FieldLegend>
          <div className="flex max-h-40 flex-col gap-2 overflow-y-auto rounded-lg border p-3">
            <QueryState isLoading={workspaces.isLoading} error={workspaces.error} rows={1} />
            {list.map((w) => (
              <Field key={w.id} orientation="horizontal">
                <Checkbox
                  id={`user-ws-${w.id}`}
                  checked={value.workspaceIds.includes(w.id)}
                  onCheckedChange={(on) => {
                    const others = value.workspaceIds.filter((id) => id !== w.id)
                    onChange({ ...value, workspaceIds: on === true ? [...others, w.id] : others })
                  }}
                />
                <FieldLabel htmlFor={`user-ws-${w.id}`} className="font-normal">
                  {w.name}
                </FieldLabel>
              </Field>
            ))}
          </div>
          {workspaceError && <FieldError>{workspaceError}</FieldError>}
        </FieldSet>
      )}
    </>
  )
}
