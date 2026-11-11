import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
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
import { useCreateClusterFromServer } from "@/hooks/api/use-cluster"
import { useGetServerById, useGetServerList } from "@/hooks/api/use-server"
import { applyApiErrors } from "@/lib/form-errors"

const NAME_MAX = 100
/** Ready servers offered (the Api checks k3s and readiness again). */
const SERVER_PAGE = 100

const schema = z.object({
  serverId: z.string().min(1, "Choose a server."),
  name: z.string().trim().min(1, "Enter a name.").max(NAME_MAX),
})
type AddClusterForm = z.infer<typeof schema>
const FIELDS = ["serverId", "name"] as const

/** A single-node cluster from a ready k3s server (TimeOps reads its kubeconfig over SSH per run; nothing is stored). */
export function AddClusterDialog({
  open,
  onOpenChange,
  workspaceId,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  const create = useCreateClusterFromServer(workspaceId, { meta: { skipErrorToast: true } })
  const { data: servers } = useGetServerList(open ? workspaceId : undefined, {
    status: "ready",
    pageSize: SERVER_PAGE,
  })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<AddClusterForm>({
    resolver: zodResolver(schema),
    defaultValues: { serverId: "", name: "" },
  })
  const { errors } = form.formState
  const serverId = useWatch({ control: form.control, name: "serverId" })
  const { data: server } = useGetServerById(workspaceId, serverId || undefined)
  const k3s = server?.facts?.k3sVersion

  /** Closing resets the form, so the next open starts empty. */
  const setOpen = (next: boolean) => {
    if (!next) {
      form.reset()
      setApiError(null)
    }
    onOpenChange(next)
  }

  const items = (servers?.items ?? []).map((s) => ({ value: s.id, label: `${s.name} (${s.host})` }))

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    create.mutate(
      { serverId: values.serverId, name: values.name },
      {
        onSuccess: () => setOpen(false),
        onError: (error) =>
          setApiError(
            applyApiErrors(error, FIELDS, form.setError, {
              codeFields: {
                CLUSTER_NAME_TAKEN: "name",
                CLUSTER_SERVER_NOT_K3S: "serverId",
                CLUSTER_SERVER_NOT_READY: "serverId",
                CLUSTER_SERVER_IN_USE: "serverId",
              },
            })
          ),
      }
    )
  })

  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>Add cluster from server</DialogTitle>
          <DialogDescription>
            A single-node k3s cluster on a ready server. TimeOps reaches its API through SSH; the
            kubeconfig is read per run and never stored.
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
          <FieldSet disabled={create.isPending}>
            <FieldGroup className="gap-4">
              <Field data-invalid={Boolean(errors.serverId)}>
                <FieldLabel>Server</FieldLabel>
                <Controller
                  control={form.control}
                  name="serverId"
                  render={({ field }) => (
                    <Select
                      items={items}
                      value={field.value || null}
                      onValueChange={(value) => {
                        field.onChange(value ?? "")
                        const picked = servers?.items.find((s) => s.id === value)
                        if (picked && !form.getValues("name")) form.setValue("name", picked.name)
                      }}
                    >
                      <SelectTrigger className="w-full" aria-invalid={Boolean(errors.serverId)}>
                        <SelectValue placeholder="Choose a ready server" />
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
                {serverId && server && (
                  <FieldDescription className="flex items-center gap-2 text-xs">
                    {k3s ? (
                      <ToneBadge tone="success">{k3s}</ToneBadge>
                    ) : (
                      <ToneBadge tone="warning">no k3s found</ToneBadge>
                    )}
                    {!k3s && "Install k3s on it (k3s profile) and refresh its facts."}
                  </FieldDescription>
                )}
                <FieldError errors={[errors.serverId]} />
              </Field>
              <Field data-invalid={Boolean(errors.name)}>
                <FieldLabel htmlFor="cluster-name">Name</FieldLabel>
                <Input
                  id="cluster-name"
                  maxLength={NAME_MAX}
                  aria-invalid={Boolean(errors.name)}
                  {...form.register("name")}
                />
                <FieldError errors={[errors.name]} />
              </Field>
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => setOpen(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={create.isPending}>
              {create.isPending && <Spinner data-icon="inline-start" />}
              Add cluster
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
