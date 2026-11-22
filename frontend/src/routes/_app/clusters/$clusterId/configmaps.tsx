import { useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { FileCode } from "lucide-react"

import { ChipList, Mono } from "@/components/cluster-resources/cells"
import {
  type ConfigMapTarget,
  ConfigMapDetailSheet,
} from "@/components/cluster-resources/configmap-detail-sheet"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { IconButton } from "@/components/shared/icon-button"

export const Route = createFileRoute("/_app/clusters/$clusterId/configmaps")({
  component: ConfigMapsPage,
})

function ConfigMapsPage() {
  const { clusterId } = Route.useParams()
  const [detailOf, setDetailOf] = useState<ConfigMapTarget | null>(null)

  return (
    <>
      <ResourceListPage
        kind="configmaps"
        title="ConfigMaps"
        description="Non-secret configuration. Open Detail to view or change values, or edit the YAML."
        icon={FileCode}
        searchText={(c) => Object.keys(c.data).join(" ")}
        columns={[
          {
            id: "keys",
            header: "Keys",
            cell: (c) => <ChipList items={[...Object.keys(c.data), ...c.binaryKeys]} max={4} />,
            sort: (c) => Object.keys(c.data).length + c.binaryKeys.length,
          },
          {
            id: "count",
            header: "Count",
            cell: (c) => <Mono>{Object.keys(c.data).length + c.binaryKeys.length}</Mono>,
            sort: (c) => Object.keys(c.data).length + c.binaryKeys.length,
          },
        ]}
        rowActions={(c) => (
          <IconButton
            icon="detail"
            label={`Details of ${c.meta.name}`}
            onClick={() => setDetailOf({ name: c.meta.name, namespace: c.meta.namespace ?? "" })}
          />
        )}
      />
      <ConfigMapDetailSheet
        clusterId={clusterId}
        target={detailOf}
        onOpenChange={(open) => !open && setDetailOf(null)}
      />
    </>
  )
}
