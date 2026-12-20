import type { AppliedVariable } from "@/@types/models"

/** The workspace variables a run used, with the values it applied (not secret), under the run's title. */
export function UsedVariables({ variables }: { variables: AppliedVariable[] }) {
  if (variables.length === 0) return null
  return (
    <div className="text-xs text-muted-foreground">
      Variables:
      <ul className="mt-0.5 max-h-32 space-y-0.5 overflow-y-auto font-mono">
        {variables.map((v) => (
          <li key={v.name} className="flex gap-2">
            <span className="shrink-0">{v.groupName ? `${v.name} (${v.groupName})` : v.name}</span>
            <span className="max-w-xl truncate text-subtle-foreground" title={v.value}>
              {v.value}
            </span>
          </li>
        ))}
      </ul>
    </div>
  )
}
