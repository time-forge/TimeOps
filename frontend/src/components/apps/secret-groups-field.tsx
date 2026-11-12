import { Link } from "@tanstack/react-router"

import type { SecretGroup } from "@/@types/models"
import { IconButton } from "@/components/shared/icon-button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { APP_MAX_SECRET_GROUPS } from "@/lib/secret-group"

/** Select value of the "add a group" picker before a choice. */
const NONE = ""

/**
 * The application's secret groups in resolution order: for a name held by several, the **last** one wins. Add, remove,
 * move up / down. Groups whose scopes exclude the application are refused by the Api on save.
 */
export function SecretGroupsField({
  groups,
  value,
  onChange,
  disabled,
}: {
  groups: SecretGroup[]
  value: string[]
  onChange: (ids: string[]) => void
  disabled?: boolean
}) {
  const byId = new Map(groups.map((g) => [g.id, g]))
  const available = groups
    .filter((g) => !value.includes(g.id))
    .map((g) => ({ value: g.id, label: g.name }))
  const move = (index: number, delta: number) => {
    const next = [...value]
    const [item] = next.splice(index, 1)
    next.splice(index + delta, 0, item)
    onChange(next)
  }

  return (
    <div className="space-y-2">
      <ol className="space-y-1.5">
        {value.map((id, index) => (
          <li key={id} className="flex items-center gap-2 rounded-md border px-2 py-1 text-xs">
            <span className="w-4 text-right text-muted-foreground">{index + 1}</span>
            <span className="font-mono font-semibold">{byId.get(id)?.name ?? id}</span>
            {index === value.length - 1 && value.length > 1 && (
              <span className="text-[11px] text-muted-foreground">wins on conflicts</span>
            )}
            <div className="ml-auto flex gap-0.5">
              <IconButton
                icon="previous"
                label="Move up"
                size="xs"
                iconClassName="rotate-90"
                disabled={disabled || index === 0}
                onClick={() => move(index, -1)}
              />
              <IconButton
                icon="next"
                label="Move down"
                size="xs"
                iconClassName="rotate-90"
                disabled={disabled || index === value.length - 1}
                onClick={() => move(index, 1)}
              />
              <IconButton
                icon="close"
                label={`Detach ${byId.get(id)?.name ?? "group"}`}
                size="xs"
                disabled={disabled || value.length === 1}
                onClick={() => onChange(value.filter((v) => v !== id))}
              />
            </div>
          </li>
        ))}
      </ol>
      {available.length > 0 && value.length < APP_MAX_SECRET_GROUPS ? (
        <Select
          items={[{ value: NONE, label: "Attach a group…" }, ...available]}
          value={NONE}
          onValueChange={(v) => v && onChange([...value, v])}
          disabled={disabled}
        >
          <SelectTrigger size="sm" className="w-56" aria-label="Attach a secret group">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {available.map((g) => (
              <SelectItem key={g.value} value={g.value} className="font-mono">
                {g.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      ) : (
        groups.length <= 1 && (
          <p className="text-[11px] text-muted-foreground">
            Create more groups (e.g. one per environment) on the{" "}
            <Link to="/secrets" className="text-info hover:underline">
              Secrets
            </Link>{" "}
            page.
          </p>
        )
      )}
    </div>
  )
}
