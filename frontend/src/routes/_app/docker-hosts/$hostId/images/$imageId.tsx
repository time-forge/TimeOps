import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { toast } from "sonner"

import { AddImageTagDialog } from "@/components/docker/add-image-tag-dialog"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { StickyTop } from "@/components/shared/sticky-top"
import { Button } from "@/components/ui/button"
import { Card, CardAction, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import {
  useDeleteDockerImage,
  useGetDockerHostList,
  useGetDockerImage,
  useRemoveDockerImageTag,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorCode } from "@/lib/api-response"
import { builtBy } from "@/lib/build-labels"
import { formatAgo, formatBytes } from "@/lib/format"

export const Route = createFileRoute("/_app/docker-hosts/$hostId/images/$imageId")({
  component: DockerImagePage,
})

/** The Api's error code for an image the host does not have (docs/api/docker.md). */
const IMAGE_NOT_FOUND = "DOCKER_IMAGE_NOT_FOUND"
const SHORT_ID = 12

/** `sha256:abc…` → the 12 characters Docker's CLI shows. */
const shortId = (id: string) => id.replace(/^sha256:/, "").slice(0, SHORT_ID)

/**
 * One image of a Docker host: what inspect reports (never its environment, command or entrypoint: a Dockerfile ENV may
 * hold a value), its tags (add one, remove one of several), the containers using it, its labels and the TimeOps build
 * that made it. Delete as on the host's list.
 */
function DockerImagePage() {
  const { hostId, imageId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)
  const { data, isLoading, error } = useGetDockerImage(workspaceId, hostId, imageId)
  const removeTag = useRemoveDockerImageTag(workspaceId)
  const remove = useDeleteDockerImage(workspaceId)
  const [adding, setAdding] = useState(false)
  const [untagging, setUntagging] = useState<string | null>(null)
  const [deleting, setDeleting] = useState(false)

  if (!data) {
    if (getErrorCode(error) === IMAGE_NOT_FOUND) {
      return (
        <div className="p-6">
          <div className="space-y-2 rounded-xl border bg-card p-12 text-center">
            <p className="text-sm font-medium">No image {shortId(imageId)}</p>
            <p className="text-xs text-muted-foreground">It was deleted from the host.</p>
            <Button
              variant="outline"
              size="sm"
              render={<Link to="/docker-hosts/$hostId/images" params={{ hostId }} />}
            >
              <Icon name="back" data-icon="inline-start" />
              All images
            </Button>
          </div>
        </div>
      )
    }
    return (
      <div className="p-6">
        <QueryState isLoading={isLoading} error={error} />
      </div>
    )
  }

  const image = data
  const title = image.tags[0] ?? shortId(image.id)
  const inUse = image.containers.length > 0
  const build = builtBy(image.labels, workspaceId)
  const labels = Object.entries(image.labels).sort(([a], [b]) => a.localeCompare(b))

  return (
    <div className="flex flex-col gap-6 p-6">
      <StickyTop padding="detail">
        <div className="rounded-xl border bg-card p-5">
          <div className="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
            <div className="min-w-0 space-y-1.5">
              <div className="flex flex-wrap items-center gap-3">
                <Button
                  variant="ghost"
                  size="icon-sm"
                  aria-label="Back to images"
                  render={<Link to="/docker-hosts/$hostId/images" params={{ hostId }} />}
                >
                  <Icon name="back" />
                </Button>
                <h1 className="truncate font-mono text-page-title">{title}</h1>
                {inUse ? (
                  <ToneBadge tone="success">in use</ToneBadge>
                ) : (
                  <ToneBadge tone="muted">unused</ToneBadge>
                )}
                {build &&
                  (build.sameWorkspace ? (
                    <Link to="/builds/$runId" params={{ runId: build.buildId }}>
                      <ToneBadge tone="info">
                        TimeOps build{build.commit ? ` · ${build.commit}` : ""}
                      </ToneBadge>
                    </Link>
                  ) : (
                    <ToneBadge tone="muted">TimeOps build</ToneBadge>
                  ))}
              </div>
              <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground">
                <span>{host?.name ?? "Docker host"}</span>
                <span aria-hidden>·</span>
                <span className="font-mono text-subtle-foreground" title={image.id}>
                  {shortId(image.id)}
                </span>
                <span aria-hidden>·</span>
                <span>{formatBytes(image.sizeBytes)}</span>
                {image.createdAt && (
                  <>
                    <span aria-hidden>·</span>
                    <span>Created {formatAgo(image.createdAt)}</span>
                  </>
                )}
              </div>
            </div>
            <div className="flex shrink-0 flex-wrap items-center gap-2">
              <Button variant="outline" onClick={() => setAdding(true)}>
                <Icon name="add" data-icon="inline-start" />
                Add tag
              </Button>
              <Button
                variant="outline"
                disabled={inUse || remove.isPending}
                title={inUse ? "In use: delete its containers first" : undefined}
                className="text-destructive hover:border-destructive/30 hover:bg-destructive/10 hover:text-destructive"
                onClick={() => setDeleting(true)}
              >
                <Icon name="delete" data-icon="inline-start" />
                Delete
              </Button>
            </div>
          </div>
        </div>
      </StickyTop>

      <div className="grid gap-6 lg:grid-cols-2">
        <Card>
          <CardHeader>
            <CardTitle>Image</CardTitle>
          </CardHeader>
          <CardContent>
            <dl className="grid grid-cols-[8rem_1fr] gap-x-4 gap-y-2 text-xs">
              <dt className="text-muted-foreground">Id</dt>
              <dd className="font-mono break-all text-subtle-foreground">{image.id}</dd>
              <dt className="text-muted-foreground">Platform</dt>
              <dd>
                {image.os}/{image.architecture}
                {image.variant ? `/${image.variant}` : ""}
              </dd>
              <dt className="text-muted-foreground">Size</dt>
              <dd>{formatBytes(image.sizeBytes)}</dd>
              <dt className="text-muted-foreground">Layers</dt>
              <dd>{image.layers}</dd>
              <dt className="text-muted-foreground">Created</dt>
              <dd>{image.createdAt ? new Date(image.createdAt).toLocaleString() : "—"}</dd>
              <dt className="text-muted-foreground">Exposed ports</dt>
              <dd className="font-mono">
                {image.exposedPorts.length > 0 ? image.exposedPorts.join(", ") : "—"}
              </dd>
              <dt className="text-muted-foreground">User</dt>
              <dd className="font-mono">{image.user ?? "— (root)"}</dd>
              <dt className="text-muted-foreground">Working directory</dt>
              <dd className="font-mono">{image.workingDirectory ?? "—"}</dd>
              {image.digests.length > 0 && (
                <>
                  <dt className="text-muted-foreground">Digests</dt>
                  <dd className="space-y-0.5 font-mono break-all text-subtle-foreground">
                    {image.digests.map((d) => (
                      <div key={d}>{d}</div>
                    ))}
                  </dd>
                </>
              )}
            </dl>
          </CardContent>
        </Card>

        <div className="flex flex-col gap-6">
          <Card>
            <CardHeader>
              <CardTitle>Tags</CardTitle>
              <CardAction>
                <Button variant="outline" size="sm" onClick={() => setAdding(true)}>
                  <Icon name="add" data-icon="inline-start" />
                  Add tag
                </Button>
              </CardAction>
            </CardHeader>
            <CardContent className="space-y-1">
              {image.tags.length === 0 && (
                <p className="text-xs text-muted-foreground">Untagged.</p>
              )}
              {image.tags.map((tag) => (
                <div key={tag} className="flex items-center justify-between gap-2">
                  <span className="font-mono text-sm break-all">{tag}</span>
                  <IconButton
                    icon="delete"
                    tone="danger"
                    size="sm"
                    label={
                      image.tags.length === 1
                        ? "The only tag: delete the image instead"
                        : `Remove the tag ${tag}`
                    }
                    disabled={image.tags.length === 1 || removeTag.isPending}
                    onClick={() => setUntagging(tag)}
                  />
                </div>
              ))}
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Used by</CardTitle>
            </CardHeader>
            <CardContent className="space-y-1 text-xs">
              {image.containers.length === 0 ? (
                <p className="text-muted-foreground">
                  No container (running or stopped) is made from it.
                </p>
              ) : (
                image.containers.map((name) => (
                  <Link
                    key={name}
                    to="/docker-hosts/$hostId/containers/$container"
                    params={{ hostId, container: name }}
                    className="block font-mono text-primary hover:underline"
                  >
                    {name}
                  </Link>
                ))
              )}
            </CardContent>
          </Card>
        </div>

        <Card className="lg:col-span-2">
          <CardHeader>
            <CardTitle>Labels</CardTitle>
          </CardHeader>
          <CardContent>
            {labels.length === 0 ? (
              <p className="text-xs text-muted-foreground">No labels.</p>
            ) : (
              <dl className="grid grid-cols-[minmax(0,20rem)_1fr] gap-x-4 gap-y-1 text-xs">
                {labels.map(([key, value]) => (
                  <div key={key} className="contents">
                    <dt className="font-mono break-all text-muted-foreground">{key}</dt>
                    <dd className="font-mono break-all text-subtle-foreground">{value || "—"}</dd>
                  </div>
                ))}
              </dl>
            )}
          </CardContent>
        </Card>
      </div>

      {adding && (
        <AddImageTagDialog
          open
          onOpenChange={setAdding}
          workspaceId={workspaceId}
          hostId={hostId}
          imageId={image.id}
          suggestion={image.tags[0]}
        />
      )}
      <ConfirmDialog
        open={untagging !== null}
        onOpenChange={(open) => !open && setUntagging(null)}
        title={`Remove the tag ${untagging ?? ""}`}
        description="The image keeps its other tags. An app using this tag no longer finds the image on its next apply."
        confirmLabel="Remove tag"
        pendingLabel="Removing…"
        isPending={removeTag.isPending}
        onConfirm={() =>
          untagging &&
          removeTag.mutate(
            { hostId, id: image.id, reference: untagging },
            {
              onSuccess: () => toast.success(`Removed the tag ${untagging}`),
              onSettled: () => setUntagging(null),
            }
          )
        }
      />
      <ConfirmDialog
        open={deleting}
        onOpenChange={setDeleting}
        destructive
        title={`Delete image ${title}`}
        description="Removes the image and every tag of it from the host. An image TimeOps built cannot be pulled again: build it again instead."
        confirmLabel="Delete image"
        pendingLabel="Deleting…"
        confirmText={title}
        isPending={remove.isPending}
        onConfirm={() =>
          remove.mutate(
            { hostId, id: image.id },
            {
              onSuccess: () => {
                toast.success(`Image ${title} deleted`)
                void navigate({ to: "/docker-hosts/$hostId/images", params: { hostId } })
              },
              onSettled: () => setDeleting(false),
            }
          )
        }
      />
    </div>
  )
}
