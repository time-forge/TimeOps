import { createFileRoute } from "@tanstack/react-router"
import { FileCode } from "lucide-react"

import { ChipList, Mono } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"

export const Route = createFileRoute("/_app/clusters/$clusterId/configmaps")({
  component: ConfigMapsPage,
})

function ConfigMapsPage() {
  return (
    <ResourceListPage
      kind="configmaps"
      title="ConfigMaps"
      description="Non-secret configuration. Edit the YAML to change values."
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
    />
  )
}
