import type { VariableGroup } from "@/@types/models"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { defaultGroupId } from "@/lib/variable-group"

/**
 * The application's variable group, on top of `default`: the list sent to the Api is `[default]` or `[default, picked]`,
 * and the Api resolves the last group holding a name first, so the picked group wins and `default` holds what every
 * application shares.
 */
export function VariableGroupSelect({
  groups,
  workspaceId,
  value,
  onChange,
  disabled,
  invalid,
}: {
  groups: VariableGroup[]
  workspaceId: string
  value: string[]
  onChange: (ids: string[]) => void
  disabled?: boolean
  invalid?: boolean
}) {
  const base = defaultGroupId(workspaceId)
  const picked = value.at(-1) ?? base
  const items = groups
    .slice()
    .sort((a, b) => Number(b.isDefault) - Number(a.isDefault) || a.name.localeCompare(b.name))
    .map((g) => ({ value: g.id, label: g.name }))

  return (
    <Select
      items={items}
      value={picked}
      onValueChange={(id) => id && onChange(id === base ? [base] : [base, id])}
      disabled={disabled}
    >
      <SelectTrigger className="w-full" aria-label="Variable group" aria-invalid={invalid}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {items.map((item) => (
          <SelectItem key={item.value} value={item.value}>
            <span className="font-mono">{item.label}</span>
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}
