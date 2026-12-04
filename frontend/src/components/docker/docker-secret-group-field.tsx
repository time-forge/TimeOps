import type { SecretGroup } from "@/@types/models"
import { SecretGroupSelect } from "@/components/apps/secret-group-select"

/**
 * The Docker application's secret group: `default` plus one group, like Kubernetes applications. Only groups without
 * scopes are offered (scopes name clusters and namespaces; Docker host scopes come later): the Api refuses the others.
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
  onChange: (ids: string[]) => void
  disabled?: boolean
}) {
  const usable = groups.filter((g) => g.scopes.length === 0)
  const picked = usable.find((g) => g.id === value.at(-1))
  return (
    <div className="space-y-1.5">
      <SecretGroupSelect
        groups={usable}
        workspaceId={workspaceId}
        value={value}
        onChange={onChange}
        disabled={disabled}
      />
      <p className="text-xs text-muted-foreground">
        <code className="font-mono">{"${{ secrets.NAME }}"}</code> in the compose file resolves from{" "}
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
