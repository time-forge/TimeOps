import { useState } from "react"

import type { ResourceKind, ResourceMeta } from "@/@types/models"
import {
  RestartWorkloadDialog,
  ScaleWorkloadDialog,
} from "@/components/cluster-resources/resource-dialogs"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { KIND_INFO } from "@/lib/cluster-resource"

/**
 * Scale and Restart row buttons of a workload page (reference: Deployments view) and their dialogs. Use `buttons` in
 * `rowActions` and render `dialogs` once.
 */
export function useWorkloadActions(clusterId: string, kind: ResourceKind) {
  const info = KIND_INFO[kind]
  const [scaling, setScaling] = useState<{ meta: ResourceMeta; replicas: number } | null>(null)
  const [restarting, setRestarting] = useState<ResourceMeta | null>(null)

  const buttons = (meta: ResourceMeta, replicas?: number) => (
    <>
      {info.scale && replicas !== undefined && (
        <Button
          variant="ghost"
          size="sm"
          className="text-xs"
          aria-label={`Scale ${meta.name}`}
          onClick={() => setScaling({ meta, replicas })}
        >
          <Icon name="scale" data-icon="inline-start" />
          Scale
        </Button>
      )}
      {info.restart && (
        <Button
          variant="ghost"
          size="sm"
          className="text-xs"
          aria-label={`Restart ${meta.name}`}
          title="Trigger a rolling restart"
          onClick={() => setRestarting(meta)}
        >
          <Icon name="restart" data-icon="inline-start" />
          Restart
        </Button>
      )}
    </>
  )

  const dialogs = (
    <>
      <ScaleWorkloadDialog
        clusterId={clusterId}
        kind={kind}
        target={scaling?.meta ?? null}
        replicas={scaling?.replicas ?? 0}
        onOpenChange={(open) => !open && setScaling(null)}
      />
      <RestartWorkloadDialog
        clusterId={clusterId}
        kind={kind}
        target={restarting}
        onOpenChange={(open) => !open && setRestarting(null)}
      />
    </>
  )

  return { buttons, dialogs }
}
