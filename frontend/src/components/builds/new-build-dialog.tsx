import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import type { Build, BuildSourceKind } from "@/@types/models"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import {
  Field,
  FieldDescription,
  FieldError,
  FieldGroup,
  FieldLabel,
  FieldSet,
} from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import { useGetBuildOptions, useStartBuild } from "@/hooks/api/use-build"
import { useGetDockerHostList } from "@/hooks/api/use-docker"
import { useGetSourceRepositoryList } from "@/hooks/api/use-source-repository"
import { applyApiErrors } from "@/lib/form-errors"

const schema = z
  .object({
    sourceKind: z.enum(["repository", "path"]),
    repositoryId: z.string(),
    revision: z.string().trim().max(255),
    sourcePath: z.string().trim().max(1000),
    dockerHostId: z.string().min(1, "Choose the Docker host to build on."),
    dockerfilePath: z.string().trim().max(500),
    contextPath: z.string().trim().max(500),
    imageName: z.string().trim().max(255),
    imageTag: z.string().trim().max(128),
    noCache: z.boolean(),
  })
  .superRefine((values, ctx) => {
    if (values.sourceKind === "repository" && !values.repositoryId)
      ctx.addIssue({ code: "custom", path: ["repositoryId"], message: "Choose a repository." })
    if (values.sourceKind === "path" && !values.sourcePath.startsWith("/"))
      ctx.addIssue({
        code: "custom",
        path: ["sourcePath"],
        message: "Enter an absolute directory path.",
      })
  })
type BuildForm = z.infer<typeof schema>
const FIELDS = [
  "sourceKind",
  "repositoryId",
  "revision",
  "sourcePath",
  "dockerHostId",
  "dockerfilePath",
  "contextPath",
  "imageName",
  "imageTag",
  "noCache",
] as const

const codeFields: Record<string, (typeof FIELDS)[number]> = {
  BUILD_REPOSITORY_NOT_FOUND: "repositoryId",
  BUILD_HOST_NOT_FOUND: "dockerHostId",
  BUILD_HOST_BUSY: "dockerHostId",
  BUILD_PATH_NOT_ALLOWED: "sourcePath",
}

const optional = (value: string) => (value === "" ? null : value)

/**
 * Starts a build: a connected repository at a revision, or a directory inside a root the administrator allowed
 * (offered only when one is configured), built with its Dockerfile on a Docker host of the workspace.
 */
export function NewBuildDialog({
  open,
  onOpenChange,
  workspaceId,
  onStarted,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  onStarted: (build: Build) => void
}) {
  const { data: options } = useGetBuildOptions(workspaceId)
  const { data: repositories } = useGetSourceRepositoryList(workspaceId)
  const { data: hosts } = useGetDockerHostList(workspaceId)
  const start = useStartBuild(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<BuildForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      sourceKind: "repository",
      repositoryId: "",
      revision: "",
      sourcePath: "",
      dockerHostId: "",
      dockerfilePath: "",
      contextPath: "",
      imageName: "",
      imageTag: "",
      noCache: false,
    },
  })
  const { errors } = form.formState
  const sourceKind = useWatch({ control: form.control, name: "sourceKind" })
  const pathEnabled = options?.pathBuildsEnabled ?? false

  const kindItems = [
    { value: "repository", label: "Repository" },
    ...(pathEnabled ? [{ value: "path", label: "Directory on the TimeOps machine" }] : []),
  ]
  const repositoryItems = (repositories ?? []).map((r) => ({ value: r.id, label: r.name }))
  const hostItems = (hosts ?? []).map((h) => ({ value: h.id, label: h.name }))

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    const repository = values.sourceKind === "repository"
    start.mutate(
      {
        sourceKind: values.sourceKind as BuildSourceKind,
        dockerHostId: values.dockerHostId,
        repositoryId: repository ? values.repositoryId : null,
        revision: repository ? optional(values.revision) : null,
        sourcePath: repository ? null : values.sourcePath,
        buildMethod: null,
        dockerfilePath: optional(values.dockerfilePath),
        contextPath: optional(values.contextPath),
        imageName: optional(values.imageName),
        imageTag: optional(values.imageTag),
        noCache: values.noCache,
        timeoutSeconds: null,
      },
      {
        onSuccess: (build) => {
          onOpenChange(false)
          onStarted(build)
        },
        onError: (error) =>
          setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields })),
      }
    )
  })

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>New build</DialogTitle>
          <DialogDescription>
            Builds an image from a Dockerfile with BuildKit on a Docker host. The image stays in
            that host&apos;s Docker.
          </DialogDescription>
        </DialogHeader>
        {apiError && (
          <div
            role="alert"
            className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
          >
            {apiError}
          </div>
        )}
        <form onSubmit={onSubmit} noValidate>
          <FieldSet disabled={start.isPending}>
            <FieldGroup className="gap-4">
              {kindItems.length > 1 && (
                <Field>
                  <FieldLabel htmlFor="build-kind">Source</FieldLabel>
                  <Controller
                    control={form.control}
                    name="sourceKind"
                    render={({ field }) => (
                      <Select
                        items={kindItems}
                        value={field.value}
                        onValueChange={(value) => value && field.onChange(value)}
                      >
                        <SelectTrigger id="build-kind" className="w-full">
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          {kindItems.map((item) => (
                            <SelectItem key={item.value} value={item.value}>
                              {item.label}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    )}
                  />
                </Field>
              )}

              {sourceKind === "repository" ? (
                <div className="grid gap-4 sm:grid-cols-[1fr_12rem]">
                  <Field data-invalid={Boolean(errors.repositoryId)}>
                    <FieldLabel htmlFor="build-repository">Repository</FieldLabel>
                    <Controller
                      control={form.control}
                      name="repositoryId"
                      render={({ field }) => (
                        <Select
                          items={repositoryItems}
                          value={field.value || null}
                          onValueChange={(value) => field.onChange(value ?? "")}
                        >
                          <SelectTrigger
                            id="build-repository"
                            className="w-full"
                            aria-invalid={Boolean(errors.repositoryId)}
                          >
                            <SelectValue placeholder="Choose a repository" />
                          </SelectTrigger>
                          <SelectContent>
                            {repositoryItems.map((item) => (
                              <SelectItem key={item.value} value={item.value}>
                                {item.label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      )}
                    />
                    <FieldError errors={[errors.repositoryId]} />
                  </Field>
                  <Field data-invalid={Boolean(errors.revision)}>
                    <FieldLabel htmlFor="build-revision">Revision</FieldLabel>
                    <Input
                      id="build-revision"
                      placeholder="HEAD"
                      autoComplete="off"
                      spellCheck={false}
                      className="font-mono"
                      aria-invalid={Boolean(errors.revision)}
                      {...form.register("revision")}
                    />
                    <FieldError errors={[errors.revision]} />
                  </Field>
                </div>
              ) : (
                <Field data-invalid={Boolean(errors.sourcePath)}>
                  <FieldLabel htmlFor="build-path">Directory</FieldLabel>
                  <Input
                    id="build-path"
                    placeholder={`${options?.pathRoots[0] ?? "/srv"}/my-app`}
                    autoComplete="off"
                    spellCheck={false}
                    className="font-mono"
                    aria-invalid={Boolean(errors.sourcePath)}
                    {...form.register("sourcePath")}
                  />
                  <FieldDescription className="text-xs">
                    Inside {options?.pathRoots.join(", ")}. Every file of the directory is sent to
                    the host, except what .dockerignore excludes.
                  </FieldDescription>
                  <FieldError errors={[errors.sourcePath]} />
                </Field>
              )}

              <Field data-invalid={Boolean(errors.dockerHostId)}>
                <FieldLabel htmlFor="build-host">Docker host</FieldLabel>
                <Controller
                  control={form.control}
                  name="dockerHostId"
                  render={({ field }) => (
                    <Select
                      items={hostItems}
                      value={field.value || null}
                      onValueChange={(value) => field.onChange(value ?? "")}
                    >
                      <SelectTrigger
                        id="build-host"
                        className="w-full"
                        aria-invalid={Boolean(errors.dockerHostId)}
                      >
                        <SelectValue placeholder="Choose a Docker host" />
                      </SelectTrigger>
                      <SelectContent>
                        {hostItems.map((item) => (
                          <SelectItem key={item.value} value={item.value}>
                            {item.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  )}
                />
                <FieldDescription className="text-xs">
                  Needs Docker buildx (Docker Engine 23 or later). One build per host at a time.
                </FieldDescription>
                <FieldError errors={[errors.dockerHostId]} />
              </Field>

              <div className="grid gap-4 sm:grid-cols-2">
                <Field data-invalid={Boolean(errors.contextPath)}>
                  <FieldLabel htmlFor="build-context">Context</FieldLabel>
                  <Input
                    id="build-context"
                    placeholder="."
                    autoComplete="off"
                    spellCheck={false}
                    className="font-mono"
                    aria-invalid={Boolean(errors.contextPath)}
                    {...form.register("contextPath")}
                  />
                  <FieldError errors={[errors.contextPath]} />
                </Field>
                <Field data-invalid={Boolean(errors.dockerfilePath)}>
                  <FieldLabel htmlFor="build-dockerfile">Dockerfile</FieldLabel>
                  <Input
                    id="build-dockerfile"
                    placeholder="Dockerfile"
                    autoComplete="off"
                    spellCheck={false}
                    className="font-mono"
                    aria-invalid={Boolean(errors.dockerfilePath)}
                    {...form.register("dockerfilePath")}
                  />
                  <FieldError errors={[errors.dockerfilePath]} />
                </Field>
                <Field data-invalid={Boolean(errors.imageName)}>
                  <FieldLabel htmlFor="build-image">Image name</FieldLabel>
                  <Input
                    id="build-image"
                    placeholder="From the source's name"
                    autoComplete="off"
                    spellCheck={false}
                    className="font-mono"
                    aria-invalid={Boolean(errors.imageName)}
                    {...form.register("imageName")}
                  />
                  <FieldError errors={[errors.imageName]} />
                </Field>
                <Field data-invalid={Boolean(errors.imageTag)}>
                  <FieldLabel htmlFor="build-tag">Tag</FieldLabel>
                  <Input
                    id="build-tag"
                    placeholder={sourceKind === "repository" ? "Short commit SHA" : "latest"}
                    autoComplete="off"
                    spellCheck={false}
                    className="font-mono"
                    aria-invalid={Boolean(errors.imageTag)}
                    {...form.register("imageTag")}
                  />
                  <FieldError errors={[errors.imageTag]} />
                </Field>
              </div>
              <FieldDescription className="text-xs">
                Context is relative to the source; Dockerfile is relative to the context.
              </FieldDescription>

              <Controller
                control={form.control}
                name="noCache"
                render={({ field }) => (
                  <Field orientation="horizontal">
                    <Checkbox
                      id="build-no-cache"
                      checked={field.value}
                      onCheckedChange={(checked) => field.onChange(checked === true)}
                    />
                    <FieldLabel htmlFor="build-no-cache" className="font-normal">
                      Build without the cache
                    </FieldLabel>
                  </Field>
                )}
              />
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={start.isPending}>
              {start.isPending && <Spinner data-icon="inline-start" />}
              Start build
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
