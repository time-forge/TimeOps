import { createFileRoute } from "@tanstack/react-router"
import { KeyRound } from "lucide-react"

import { ChipList, Mono } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { formatBytes } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/$clusterId/secrets")({
  component: SecretsPage,
})

/** Key names and sizes only: TimeOps never shows or edits Secret values (yet). */
function SecretsPage() {
  return (
    <ResourceListPage
      kind="secrets"
      title="Secrets"
      description="Key names and sizes only: values are never sent to the browser."
      icon={KeyRound}
      searchText={(s) => `${s.type ?? ""} ${s.keys.map((k) => k.name).join(" ")}`}
      columns={[
        {
          id: "type",
          header: "Type",
          cell: (s) => <Mono muted>{s.type}</Mono>,
          sort: (s) => s.type ?? "",
        },
        {
          id: "keys",
          header: "Keys",
          cell: (s) => (
            <ChipList items={s.keys.map((k) => `${k.name} · ${formatBytes(k.bytes)}`)} max={4} />
          ),
          sort: (s) => s.keys.length,
        },
      ]}
    />
  )
}
