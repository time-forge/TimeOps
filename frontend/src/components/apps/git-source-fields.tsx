import { Link } from "@tanstack/react-router"
import { Controller, type Control, type FieldErrors, type UseFormRegister } from "react-hook-form"

import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Textarea } from "@/components/ui/textarea"
import { useGetSourceRepositoryList } from "@/hooks/api/use-source-repository"
import { GIT_PATH_MAX, GIT_REVISION_MAX, type AppFormValues } from "@/lib/app-form"

/**
 * Git source of an application: a connected repository, the directory holding Chart.yaml or YAML manifests, the
 * revision every run fetches, and value files of the chart (one per line).
 */
export function GitSourceFields({
  workspaceId,
  control,
  register,
  errors,
  onPathBlur,
}: {
  workspaceId?: string
  control: Control<AppFormValues, unknown, unknown>
  register: UseFormRegister<AppFormValues>
  errors: FieldErrors<AppFormValues>
  onPathBlur: () => void
}) {
  const { data: repositories, isLoading } = useGetSourceRepositoryList(workspaceId)
  const items = (repositories ?? []).map((r) => ({ value: r.id, label: r.name }))

  return (
    <>
      <div className="grid gap-4 md:grid-cols-3">
        <Field data-invalid={Boolean(errors.gitRepositoryId)}>
          <FieldLabel>Repository</FieldLabel>
          <Controller
            control={control}
            name="gitRepositoryId"
            render={({ field }) => (
              <Select
                items={items}
                value={field.value || null}
                onValueChange={(v) => field.onChange(v ?? "")}
              >
                <SelectTrigger className="w-full" aria-invalid={Boolean(errors.gitRepositoryId)}>
                  <SelectValue placeholder={isLoading ? "Loading…" : "Choose a repository"} />
                </SelectTrigger>
                <SelectContent>
                  {items.map((item) => (
                    <SelectItem key={item.value} value={item.value}>
                      {item.label}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            )}
          />
          {!isLoading && items.length === 0 && (
            <FieldDescription className="text-xs">
              No repository yet:{" "}
              <Link to="/repositories" className="underline">
                connect one
              </Link>
              .
            </FieldDescription>
          )}
          <FieldError errors={[errors.gitRepositoryId]} />
        </Field>
        <Field data-invalid={Boolean(errors.gitPath)}>
          <FieldLabel htmlFor="app-git-path">Path</FieldLabel>
          <Input
            id="app-git-path"
            placeholder="apps/web"
            className="font-mono"
            autoComplete="off"
            spellCheck={false}
            maxLength={GIT_PATH_MAX}
            aria-invalid={Boolean(errors.gitPath)}
            {...register("gitPath", { onBlur: onPathBlur })}
          />
          <FieldDescription className="text-xs">
            The directory with Chart.yaml or YAML manifests. Empty = the repository root.
          </FieldDescription>
          <FieldError errors={[errors.gitPath]} />
        </Field>
        <Field data-invalid={Boolean(errors.gitRevision)}>
          <FieldLabel htmlFor="app-git-revision">Revision</FieldLabel>
          <Input
            id="app-git-revision"
            placeholder="HEAD"
            className="font-mono"
            autoComplete="off"
            spellCheck={false}
            maxLength={GIT_REVISION_MAX}
            aria-invalid={Boolean(errors.gitRevision)}
            {...register("gitRevision")}
          />
          <FieldDescription className="text-xs">
            A branch, a tag or a commit SHA. Empty = the default branch. Every run records the
            commit it deployed.
          </FieldDescription>
          <FieldError errors={[errors.gitRevision]} />
        </Field>
      </div>
      <Field data-invalid={Boolean(errors.gitValueFiles)}>
        <FieldLabel htmlFor="app-git-values">Value files (optional)</FieldLabel>
        <Textarea
          id="app-git-values"
          rows={2}
          placeholder="values-prod.yaml"
          className="font-mono text-xs"
          spellCheck={false}
          aria-invalid={Boolean(errors.gitValueFiles)}
          {...register("gitValueFiles")}
        />
        <FieldDescription className="text-xs">
          Helm charts only: files relative to the path, one per line, applied in order before the
          values below.
        </FieldDescription>
        <FieldError errors={[errors.gitValueFiles]} />
      </Field>
    </>
  )
}
