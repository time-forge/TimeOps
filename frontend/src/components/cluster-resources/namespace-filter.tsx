import { useNavigate, useSearch } from "@tanstack/react-router"

import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { useGetNamespaceNames } from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

const ALL = "__all__"

/** The cluster pages' namespace filter; the choice lives in `?ns=` so every page and link keeps it. */
export function NamespaceFilter({ clusterId }: { clusterId: string }) {
  const { data } = useGetNamespaceNames(useWorkspaceId(), clusterId)
  const { ns } = useSearch({ strict: false }) as { ns?: string }
  const navigate = useNavigate()
  const names = data ?? []
  // Keep a namespace from the URL selectable even before (or without) the list.
  const options = ns && !names.includes(ns) ? [ns, ...names] : names
  const items = [
    { value: ALL, label: "All namespaces" },
    ...options.map((name) => ({ value: name, label: name })),
  ]

  return (
    <Select
      items={items}
      value={ns ?? ALL}
      onValueChange={(value) =>
        void navigate({
          to: ".",
          search: (prev: Record<string, unknown>) => ({
            ...prev,
            ns: value && value !== ALL ? value : undefined,
          }),
        })
      }
    >
      <SelectTrigger size="sm" className="w-48 font-mono text-xs" aria-label="Namespace">
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {items.map((item) => (
          <SelectItem key={item.value} value={item.value} className="font-mono text-xs">
            {item.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}
