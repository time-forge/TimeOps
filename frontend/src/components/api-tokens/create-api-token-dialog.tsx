import { zodResolver } from "@hookform/resolvers/zod"
import { useQuery } from "@tanstack/react-query"
import { useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import type { CreatedApiToken } from "@/@types/models"
import { QueryState } from "@/components/shared/query-state"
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
  FieldContent,
  FieldDescription,
  FieldError,
  FieldGroup,
  FieldLabel,
  FieldLegend,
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
import { useCreateApiToken } from "@/hooks/api/use-api-token"
import { WORKSPACE_LIST_QUERY_KEY } from "@/hooks/use-workspace-id"
import {
  API_TOKEN_DEFAULT_EXPIRY_DAYS,
  API_TOKEN_EXPIRY_DAYS,
  API_TOKEN_NAME_MAX,
  API_TOKEN_SCOPE_LOGS,
  API_TOKEN_SCOPE_READ,
  API_TOKEN_SCOPES,
} from "@/lib/api-token"
import { applyApiErrors } from "@/lib/form-errors"
import { workspaceService } from "@/services/api/workspace-service"

const schema = z
  .object({
    name: z.string().trim().min(1, "Enter a name.").max(API_TOKEN_NAME_MAX),
    allWorkspaces: z.boolean(),
    workspaceIds: z.array(z.string()),
    scopes: z.array(z.string()).min(1, "Choose at least one scope."),
    expiresInDays: z.number(),
  })
  .refine((v) => v.allWorkspaces || v.workspaceIds.length > 0, {
    path: ["workspaceIds"],
    message: "Select at least one workspace, or all workspaces.",
  })
type TokenForm = z.infer<typeof schema>
const FIELDS = ["name", "allWorkspaces", "workspaceIds", "scopes", "expiresInDays"] as const
const codeFields: Record<string, (typeof FIELDS)[number]> = {
  API_TOKEN_NAME_TAKEN: "name",
  API_TOKEN_WORKSPACE_NOT_FOUND: "workspaceIds",
}
const expiryItems = API_TOKEN_EXPIRY_DAYS.map((days) => ({
  value: String(days),
  label: `${days} days`,
}))

/** A new personal access token: name, workspaces, scopes, expiry. `onCreated` receives the value (shown once). */
export function CreateApiTokenDialog({
  open,
  onOpenChange,
  onCreated,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  onCreated: (created: CreatedApiToken) => void
}) {
  const create = useCreateApiToken({ meta: { skipErrorToast: true } })
  const workspaces = useQuery({
    queryKey: WORKSPACE_LIST_QUERY_KEY,
    queryFn: workspaceService.getList,
    staleTime: Infinity,
  })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<TokenForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: "",
      allWorkspaces: false,
      workspaceIds: [],
      // Logs ticked by default so debugging works with one token; untick for a public connector.
      scopes: [API_TOKEN_SCOPE_READ, API_TOKEN_SCOPE_LOGS],
      expiresInDays: API_TOKEN_DEFAULT_EXPIRY_DAYS,
    },
  })
  const { errors } = form.formState
  const allWorkspaces = useWatch({ control: form.control, name: "allWorkspaces" })
  const pending = create.isPending

  /** Closing discards the draft and the last error, so the dialog opens clean. */
  const changeOpen = (next: boolean) => {
    if (pending) return
    if (!next) {
      form.reset()
      setApiError(null)
    }
    onOpenChange(next)
  }

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    create.mutate(
      { ...values, workspaceIds: values.allWorkspaces ? [] : values.workspaceIds },
      {
        onSuccess: (created) => {
          // Not changeOpen: `pending` is still true while this callback runs.
          form.reset()
          setApiError(null)
          onOpenChange(false)
          onCreated(created)
        },
        onError: (error) =>
          setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields })),
      }
    )
  })

  const toggle = (list: string[], value: string, on: boolean) =>
    on ? [...list, value] : list.filter((item) => item !== value)

  return (
    <Dialog open={open} onOpenChange={changeOpen}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>New access token</DialogTitle>
          <DialogDescription>
            For MCP clients such as Claude. The token acts as you, limited to the workspaces and
            scopes you choose.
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
        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          <FieldSet disabled={pending}>
            <FieldGroup className="gap-5">
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-[1fr_9rem]">
                <Field data-invalid={Boolean(errors.name)}>
                  <FieldLabel htmlFor="api-token-name">Name</FieldLabel>
                  <Input
                    id="api-token-name"
                    placeholder="Claude Code laptop"
                    autoComplete="off"
                    aria-invalid={Boolean(errors.name)}
                    {...form.register("name")}
                  />
                  <FieldError errors={[errors.name]} />
                </Field>
                <Field>
                  <FieldLabel>Expires in</FieldLabel>
                  <Controller
                    control={form.control}
                    name="expiresInDays"
                    render={({ field }) => (
                      <Select
                        items={expiryItems}
                        value={String(field.value)}
                        onValueChange={(v) => v && field.onChange(Number(v))}
                      >
                        <SelectTrigger className="w-full" aria-label="Expires in">
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          {expiryItems.map((item) => (
                            <SelectItem key={item.value} value={item.value}>
                              {item.label}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    )}
                  />
                </Field>
              </div>

              <FieldSet data-invalid={Boolean(errors.workspaceIds)}>
                <FieldLegend variant="label">Workspaces</FieldLegend>
                <Controller
                  control={form.control}
                  name="allWorkspaces"
                  render={({ field }) => (
                    <Field orientation="horizontal">
                      <Checkbox
                        id="api-token-all"
                        checked={field.value}
                        onCheckedChange={(v) => field.onChange(v === true)}
                      />
                      <FieldLabel htmlFor="api-token-all" className="font-normal">
                        All workspaces I can access
                      </FieldLabel>
                    </Field>
                  )}
                />
                {!allWorkspaces && (
                  <Controller
                    control={form.control}
                    name="workspaceIds"
                    render={({ field }) => (
                      <div className="flex max-h-40 flex-col gap-2 overflow-y-auto rounded-lg border p-3">
                        <QueryState
                          isLoading={workspaces.isLoading}
                          error={workspaces.error}
                          rows={2}
                        />
                        {(workspaces.data ?? []).map((w) => (
                          <Field key={w.id} orientation="horizontal">
                            <Checkbox
                              id={`api-token-ws-${w.id}`}
                              checked={field.value.includes(w.id)}
                              onCheckedChange={(v) =>
                                field.onChange(toggle(field.value, w.id, v === true))
                              }
                            />
                            <FieldLabel htmlFor={`api-token-ws-${w.id}`} className="font-normal">
                              {w.name}
                              <span className="font-mono text-xs text-muted-foreground">
                                {w.slug}
                              </span>
                            </FieldLabel>
                          </Field>
                        ))}
                      </div>
                    )}
                  />
                )}
                <FieldError errors={[errors.workspaceIds]} />
              </FieldSet>

              <FieldSet data-invalid={Boolean(errors.scopes)}>
                <FieldLegend variant="label">Scopes</FieldLegend>
                <Controller
                  control={form.control}
                  name="scopes"
                  render={({ field }) => (
                    <div className="flex flex-col gap-3">
                      {API_TOKEN_SCOPES.map((scope) => (
                        <Field key={scope.value} orientation="horizontal">
                          <Checkbox
                            id={`api-token-scope-${scope.value}`}
                            checked={field.value.includes(scope.value)}
                            onCheckedChange={(v) =>
                              field.onChange(toggle(field.value, scope.value, v === true))
                            }
                          />
                          <FieldContent>
                            <FieldLabel
                              htmlFor={`api-token-scope-${scope.value}`}
                              className="font-normal"
                            >
                              {scope.label}
                              <span className="font-mono text-xs text-muted-foreground">
                                {scope.value}
                              </span>
                            </FieldLabel>
                            <FieldDescription className="text-xs">
                              {scope.description}
                            </FieldDescription>
                          </FieldContent>
                        </Field>
                      ))}
                    </div>
                  )}
                />
                <FieldError errors={[errors.scopes]} />
              </FieldSet>
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => changeOpen(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending}>
              {pending && <Spinner data-icon="inline-start" />}
              Create token
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
