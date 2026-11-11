import { useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { KeyRound } from "lucide-react"

import { ChipList, Mono } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import {
  type SecretTarget,
  SecretDetailSheet,
} from "@/components/cluster-resources/secret-detail-sheet"
import { IconButton } from "@/components/shared/icon-button"
import { formatBytes } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/$clusterId/secrets")({
  component: SecretsPage,
})

/** The list shows key names and sizes only; values are read in the Detail sheet (masked, audited). */
function SecretsPage() {
  const { clusterId } = Route.useParams()
  const [detailOf, setDetailOf] = useState<SecretTarget | null>(null)

  return (
    <>
      <ResourceListPage
        kind="secrets"
        title="Secrets"
        description="Key names and sizes here; open Detail to view or change values (recorded in the audit log)."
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
        rowActions={(s) => (
          <IconButton
            icon="detail"
            label={`Details of ${s.meta.name}`}
            onClick={() => setDetailOf({ name: s.meta.name, namespace: s.meta.namespace ?? "" })}
          />
        )}
      />
      <SecretDetailSheet
        clusterId={clusterId}
        target={detailOf}
        onOpenChange={(open) => !open && setDetailOf(null)}
      />
    </>
  )
}
