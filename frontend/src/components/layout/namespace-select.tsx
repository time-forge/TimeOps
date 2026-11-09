import { useNavigate, useSearch } from "@tanstack/react-router"
import { Filter } from "lucide-react"

import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { useGetNamespaces } from "@/hooks/api/use-kube"

const ALL = "__all__"

/** Namespace filter of the current cluster, kept in the `ns` search param so links preserve it. */
export function NamespaceSelect({ clusterId }: { clusterId: string }) {
  const { ns } = useSearch({ from: "/_app/clusters/$clusterId" })
  const navigate = useNavigate()
  const { data: namespaces = [] } = useGetNamespaces(clusterId)

  const items = [
    { value: ALL, label: "All namespaces" },
    ...namespaces.map((n) => ({ value: n, label: n })),
  ]

  return (
    <Select
      items={items}
      value={ns ?? ALL}
      onValueChange={(value) => {
        const next = value && value !== ALL ? value : undefined
        void navigate({ to: ".", search: (prev) => ({ ...prev, ns: next }) })
      }}
    >
      <SelectTrigger size="sm" className="w-48">
        <Filter className="text-muted-foreground" />
        <span className="text-muted-foreground">ns:</span>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {items.map((item) => (
          <SelectItem key={item.value} value={item.value}>
            {item.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}
