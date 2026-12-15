import type { Workspace } from "@/@types/models"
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
import { SYSTEM_ADMIN_OPTION, USER_ROLE_OPTIONS, type UserRoleChoice } from "@/lib/user-role"

/** One role select for new and existing users; workspaces to tick only when there are several. */
export function UserRoleFields({
  value,
  onChange,
  error,
  workspaces,
}: {
  value: UserRoleChoice
  onChange: (value: UserRoleChoice) => void
  error: string | null
  workspaces: { data?: Workspace[]; isLoading: boolean; error: unknown }
}) {
  const list = workspaces.data ?? []
  const choosesWorkspaces = value.role !== SYSTEM_ADMIN_OPTION && list.length !== 1

  return (
    <>
      <Field data-invalid={Boolean(error) && !choosesWorkspaces}>
        <FieldLabel>Role</FieldLabel>
        <Select
          items={USER_ROLE_OPTIONS}
          value={value.role}
          onValueChange={(role) => role && onChange({ ...value, role })}
        >
          <SelectTrigger className="w-full" aria-label="Role">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {USER_ROLE_OPTIONS.map((option) => (
              <SelectItem key={option.value} value={option.value}>
                {option.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <FieldDescription className="text-xs">
          {USER_ROLE_OPTIONS.find((option) => option.value === value.role)?.description}
        </FieldDescription>
        {error && !choosesWorkspaces && <FieldError>{error}</FieldError>}
      </Field>

      {choosesWorkspaces && (
        <FieldSet data-invalid={Boolean(error)}>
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
          {error && <FieldError>{error}</FieldError>}
        </FieldSet>
      )}

      {/* TODO(SEC-30): remove once every service checks workspace roles. */}
      <p className="rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs">
        Workspace roles do not limit access yet: for now, everyone who can sign in can use every
        workspace, including server files and terminals. Only add people you trust with that.
      </p>
    </>
  )
}
