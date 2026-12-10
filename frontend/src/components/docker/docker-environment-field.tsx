import { EnvironmentField } from "@/components/apps/environment-field"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"

/**
 * A Docker app's environment (spec 2026-12-09-docker-app-environments-design): the host's rules pre-fill it for a new
 * app until the user picks one; "New environment…" creates one and selects it.
 */
export function DockerEnvironmentField({
  workspaceId,
  dockerHostId,
  value,
  onChange,
  onPrefill,
  prefill,
  disabled,
  error,
}: {
  workspaceId?: string
  dockerHostId?: string
  /** "" = none. */
  value: string
  onChange: (environmentId: string) => void
  onPrefill: (environmentId: string) => void
  /** Follow the rules' default (new app, not picked by the user yet). */
  prefill: boolean
  disabled?: boolean
  error?: string | null
}) {
  return (
    <Field data-invalid={Boolean(error)}>
      <FieldLabel>Environment</FieldLabel>
      <EnvironmentField
        workspaceId={workspaceId}
        dockerHostId={dockerHostId || undefined}
        value={value}
        onChange={onChange}
        onPrefill={onPrefill}
        prefill={prefill}
        disabled={disabled}
        invalid={Boolean(error)}
      />
      <FieldDescription className="text-xs">
        A protected environment asks for its name before apply and uninstall.
      </FieldDescription>
      {error && <FieldError>{error}</FieldError>}
    </Field>
  )
}
