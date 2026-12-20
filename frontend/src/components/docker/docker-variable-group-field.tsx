import type { SecretGroup } from "@/@types/models"
import { SecretGroupSelect } from "@/components/apps/secret-group-select"
import { dockerSecretGroups, isSimpleGroupLayout } from "@/lib/secret-group"

/**
 * The Docker application's secret group (`default` plus one group). Compose applications pick it here (`onChange`):
 * their references are typed in the file. Template applications pick it in "Insert secret", next to the secrets it
 * offers, so the field only shows it (no `onChange`).
 */
export function DockerSecretGroupField({
  groups,
  workspaceId,
  value,
  onChange,
  disabled,
}: {
  groups: SecretGroup[]
  workspaceId: string
  value: string[]
  /** Unset: read-only (template applications). */
  onChange?: (ids: string[]) => void
  disabled?: boolean
}) {
  const usable = dockerSecretGroups(groups)
  const picked = usable.find((g) => g.id === value.at(-1))
  // An application saved with several groups (through the Api) keeps them: never rewritten from here.
  const editable = Boolean(onChange) && isSimpleGroupLayout(value, workspaceId)
  return (
    <div className="space-y-1.5">
      <SecretGroupSelect
        groups={usable}
        workspaceId={workspaceId}
        value={value}
        onChange={(ids) => onChange?.(ids)}
        disabled={!editable || disabled}
      />
      <p className="text-xs text-muted-foreground">
        {!onChange && (
          <>
            Picked in <span className="font-medium text-foreground">Insert secret</span>.{" "}
          </>
        )}
        <code className="font-mono">{"${{ secrets.NAME }}"}</code> resolves from{" "}
        {picked && !picked.isDefault ? (
          <>
            <span className="font-mono">{picked.name}</span>, then from{" "}
            <span className="font-mono">default</span>
          </>
        ) : (
          <span className="font-mono">default</span>
        )}
        . Values are written to a private env file on the host on every apply, never in the compose
        file. Groups with scopes cannot be used by Docker apps yet.
      </p>
    </div>
  )
}
