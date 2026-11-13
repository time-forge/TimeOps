import { useEffect } from "react"

import { EnvironmentBadge } from "@/components/environments/environment-badge"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { useEnvironmentMatch, useGetEnvironmentList } from "@/hooks/api/use-environment"
import { NO_ENVIRONMENT } from "@/lib/environment"

/**
 * The application's environment. For a new application the rules pre-fill it when cluster and namespace change (until
 * the user picks one); where "Only" rules match, only their environments are offered.
 */
export function EnvironmentField({
  workspaceId,
  clusterId,
  namespace,
  value,
  onChange,
  onPrefill,
  prefill,
  disabled,
  invalid,
}: {
  workspaceId?: string
  clusterId?: string
  namespace?: string
  /** "" = none. */
  value: string
  /** The user's pick. */
  onChange: (environmentId: string) => void
  /** The rules' default, set while <paramref name="prefill"/> (does not count as the user's pick). */
  onPrefill: (environmentId: string) => void
  /** Follow the rules' default (new application, not picked by the user yet). */
  prefill: boolean
  disabled?: boolean
  invalid?: boolean
}) {
  const { data: environments } = useGetEnvironmentList(workspaceId)
  const { data: match } = useEnvironmentMatch(
    workspaceId,
    clusterId,
    namespace?.trim() || undefined
  )
  const allowed = match?.allowedEnvironmentIds ?? []

  useEffect(() => {
    if (prefill && match) onPrefill(match.defaultEnvironmentId ?? allowed[0] ?? "")
    // eslint-disable-next-line react-hooks/exhaustive-deps -- reacts to a new match only
  }, [prefill, match])

  const offered = (environments ?? []).filter(
    (e) => allowed.length === 0 || allowed.includes(e.id) || e.id === value
  )
  const items = [
    ...(allowed.length === 0 ? [{ value: NO_ENVIRONMENT, label: "No environment" }] : []),
    ...offered.map((e) => ({ value: e.id, label: e.name })),
  ]

  return (
    <Select
      items={items}
      value={value || NO_ENVIRONMENT}
      onValueChange={(v) => v && onChange(v === NO_ENVIRONMENT ? "" : v)}
      disabled={disabled}
    >
      <SelectTrigger className="w-full" aria-label="Environment" aria-invalid={invalid}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {items.map((item) => {
          const environment = offered.find((e) => e.id === item.value)
          return (
            <SelectItem key={item.value} value={item.value}>
              {environment ? <EnvironmentBadge environment={environment} /> : item.label}
            </SelectItem>
          )
        })}
      </SelectContent>
    </Select>
  )
}
