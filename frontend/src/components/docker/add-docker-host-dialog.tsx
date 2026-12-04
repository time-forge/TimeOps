import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useForm } from "react-hook-form"
import { z } from "zod"

import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Field, FieldError, FieldGroup, FieldLabel, FieldSet } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import { useCreateDockerHost } from "@/hooks/api/use-docker"
import { useGetServerList } from "@/hooks/api/use-server"
import { applyApiErrors } from "@/lib/form-errors"

const NAME_MAX = 100
const SERVER_PAGE = 100

const schema = z.object({
  serverId: z.string().min(1, "Choose a server."),
  name: z.string().trim().max(NAME_MAX),
})
type AddDockerHostForm = z.infer<typeof schema>
const FIELDS = ["serverId", "name"] as const

/** A server running Docker becomes a deploy target; TimeOps checks Docker over SSH right away. */
export function AddDockerHostDialog({
  open,
  onOpenChange,
  workspaceId,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  const create = useCreateDockerHost(workspaceId, { meta: { skipErrorToast: true } })
  const { data: servers } = useGetServerList(open ? workspaceId : undefined, {
    pageSize: SERVER_PAGE,
  })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<AddDockerHostForm>({
    resolver: zodResolver(schema),
    defaultValues: { serverId: "", name: "" },
  })
  const { errors } = form.formState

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
      { serverId: values.serverId, name: values.name || null },
      {
        onSuccess: () => setOpen(false),
        onError: (error) =>
          setApiError(
            applyApiErrors(error, FIELDS, form.setError, {
              codeFields: { DOCKER_HOST_NAME_TAKEN: "name", DOCKER_HOST_SERVER_TAKEN: "serverId" },
            })
          ),
      }
    )
  })

  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>Add Docker host</DialogTitle>
          <DialogDescription>
            A server running Docker. TimeOps reaches it over SSH (nothing is installed on it) and
            runs <span className="font-mono">docker compose</span> for your Docker applications.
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
                      onValueChange={(value) => field.onChange(value ?? "")}
                    >
                      <SelectTrigger className="w-full" aria-invalid={Boolean(errors.serverId)}>
                        <SelectValue placeholder="Choose a server" />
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
                <FieldError errors={[errors.serverId]} />
              </Field>
              <Field data-invalid={Boolean(errors.name)}>
                <FieldLabel htmlFor="docker-host-name">Name</FieldLabel>
                <Input
                  id="docker-host-name"
                  maxLength={NAME_MAX}
                  placeholder="The server's name"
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
              Add Docker host
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
