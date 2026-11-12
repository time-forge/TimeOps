import { useCallback, useState } from "react"
import { toast } from "sonner"

import type { AppResourceNode, CatalogKind, PodSummary, ResourceMeta } from "@/@types/models"
import { PodLogsSheet } from "@/components/cluster-resources/pod-logs-sheet"
import {
  DeleteResourceDialog,
  RestartWorkloadDialog,
  ScaleWorkloadDialog,
} from "@/components/cluster-resources/resource-dialogs"
import { YamlDialog } from "@/components/cluster-resources/yaml-dialog"
import type { IconName } from "@/components/shared/icons"
import { useFetchPod } from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { catalogKind, desiredReplicas } from "@/lib/app-tree"
import { KIND_INFO } from "@/lib/cluster-resource"
import { usePodShellStore } from "@/store/pod-shell"

export type NodeAction = "yaml" | "logs" | "shell" | "restart" | "scale" | "delete"

export const NODE_ACTION: Record<NodeAction, { label: string; icon: IconName }> = {
  yaml: { label: "View manifest", icon: "viewYaml" },
  logs: { label: "Logs", icon: "logs" },
  shell: { label: "Shell", icon: "shell" },
  restart: { label: "Restart", icon: "restart" },
  scale: { label: "Scale", icon: "scale" },
  delete: { label: "Delete", icon: "delete" },
}

const RUNNING = "Running"

/** What can be done on a node: the cluster pages' actions for its kind (none for kinds without a page). */
export function nodeActions(node: AppResourceNode): NodeAction[] {
  const kind = catalogKind(node)
  if (!kind || !node.uid) return []
  const info = KIND_INFO[kind]
  const actions: NodeAction[] = ["yaml"]
  if (info.logs) actions.push("logs")
  if (kind === "pods" && node.status === RUNNING) actions.push("shell")
  if (info.restart) actions.push("restart")
  if (info.scale && node.ready) actions.push("scale")
  if (info.delete) actions.push("delete")
  return actions
}

/** The node as the cluster dialogs expect it; `appId` makes them warn that the next apply restores the object. */
const metaOf = (node: AppResourceNode, appId: string): ResourceMeta => ({
  name: node.name,
  namespace: node.namespace,
  uid: node.uid ?? "",
  createdAt: node.createdAt,
  appId: node.managed ? appId : null,
})

type Pending = { kind: CatalogKind; node: AppResourceNode }

/**
 * Runs a node's actions with the cluster pages' dialogs (YAML, logs, shell, restart, scale, delete). Logs and shell
 * need the pod's containers: they read the pod first. `onDeleted` runs after a delete (e.g. closes the node sheet).
 */
export function useNodeActions(clusterId: string, appId: string, onDeleted?: () => void) {
  const fetchPod = useFetchPod(useWorkspaceId(), clusterId)
  const openShell = usePodShellStore((s) => s.open)
  const [yamlOf, setYamlOf] = useState<Pending | null>(null)
  const [logsOf, setLogsOf] = useState<PodSummary | null>(null)
  const [restarting, setRestarting] = useState<Pending | null>(null)
  const [scaling, setScaling] = useState<Pending | null>(null)
  const [deleting, setDeleting] = useState<Pending | null>(null)

  const run = useCallback(
    async (action: NodeAction, node: AppResourceNode) => {
      const kind = catalogKind(node)
      if (!kind) return
      const pending = { kind, node }
      switch (action) {
        case "yaml":
          return setYamlOf(pending)
        case "restart":
          return setRestarting(pending)
        case "scale":
          return setScaling(pending)
        case "delete":
          return setDeleting(pending)
        case "logs":
        case "shell":
          try {
            const pod = await fetchPod(node.namespace, node.name, node.uid)
            if (action === "logs") return setLogsOf(pod)
            openShell({
              clusterId,
              namespace: pod.meta.namespace ?? "",
              pod: pod.meta.name,
              containers: pod.containers,
            })
          } catch (error) {
            toast.error(getErrorMessage(error))
          }
      }
    },
    [clusterId, fetchPod, openShell]
  )

  const dialogs = (
    <>
      <YamlDialog
        clusterId={clusterId}
        kind={yamlOf?.kind ?? "pods"}
        target={yamlOf ? { name: yamlOf.node.name, namespace: yamlOf.node.namespace } : null}
        onOpenChange={(open) => !open && setYamlOf(null)}
      />
      <PodLogsSheet
        clusterId={clusterId}
        pod={logsOf}
        onOpenChange={(open) => !open && setLogsOf(null)}
      />
      <RestartWorkloadDialog
        clusterId={clusterId}
        kind={restarting?.kind ?? "deployments"}
        target={restarting ? metaOf(restarting.node, appId) : null}
        onOpenChange={(open) => !open && setRestarting(null)}
      />
      <ScaleWorkloadDialog
        clusterId={clusterId}
        kind={scaling?.kind ?? "deployments"}
        target={scaling ? metaOf(scaling.node, appId) : null}
        replicas={scaling ? desiredReplicas(scaling.node) : 0}
        onOpenChange={(open) => !open && setScaling(null)}
      />
      <DeleteResourceDialog
        clusterId={clusterId}
        kind={deleting?.kind ?? "pods"}
        target={deleting ? metaOf(deleting.node, appId) : null}
        onOpenChange={(open) => !open && setDeleting(null)}
        onDeleted={onDeleted}
      />
    </>
  )

  return { run, dialogs }
}
