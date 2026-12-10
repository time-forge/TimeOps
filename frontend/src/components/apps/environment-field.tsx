import { useEffect, useState } from "react"

import { EnvironmentBadge } from "@/components/environments/environment-badge"
import { EnvironmentDialog } from "@/components/environments/environment-dialog"
import { Icon } from "@/components/shared/icons"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectSeparator,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  useDockerHostEnvironmentMatch,
  useEnvironmentMatch,
  useGetEnvironmentList,
} from "@/hooks/api/use-environment"
import { NEW_ENVIRONMENT, NO_ENVIRONMENT } from "@/lib/environment"

/**
 * The application's environment; "New environment…" opens the environment dialog and selects the one created. For a new application the rules pre-fill it when the place changes (cluster and
 * namespace, or the Docker host; until the user picks one); where "Only" rules match, only their environments are offered.
 */
export function EnvironmentField({
  workspaceId,
  clusterId,
  namespace,
  dockerHostId,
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
  /** A Docker app's host: its rules instead of a cluster's. */
  dockerHostId?: string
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
  const [creating, setCreating] = useState(false)
  const { data: clusterMatch } = useEnvironmentMatch(
    workspaceId,
    dockerHostId ? undefined : clusterId,
    namespace?.trim() || undefined
  )
  const { data: hostMatch } = useDockerHostEnvironmentMatch(workspaceId, dockerHostId)
  const match = dockerHostId ? hostMatch : clusterMatch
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
    <>
      <Select
        items={[...items, { value: NEW_ENVIRONMENT, label: "New environment…" }]}
        value={value || NO_ENVIRONMENT}
        onValueChange={(v) => {
          if (!v) return
          if (v === NEW_ENVIRONMENT) setCreating(true)
          else onChange(v === NO_ENVIRONMENT ? "" : v)
        }}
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
          <SelectSeparator />
          <SelectItem value={NEW_ENVIRONMENT}>
            <Icon name="add" />
            New environment…
          </SelectItem>
        </SelectContent>
      </Select>
      {/* Remounted per opening: a fresh form each time. */}
      {creating && (
        <EnvironmentDialog
          open
          environment={null}
          workspaceId={workspaceId}
          onOpenChange={(open) => !open && setCreating(false)}
          onSaved={(saved) => onChange(saved.id)}
        />
      )}
    </>
  )
}
