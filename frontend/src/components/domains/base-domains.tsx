import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useForm } from "react-hook-form"
import { Globe } from "lucide-react"
import { z } from "zod"

import type { BaseDomain } from "@/@types/models"
import { DataListCard } from "@/components/shared/data-list"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { ToneBadge } from "@/components/shared/status"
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
import { Skeleton } from "@/components/ui/skeleton"
import { Spinner } from "@/components/ui/spinner"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetDockerHostList } from "@/hooks/api/use-docker"
import {
  useCheckBaseDomain,
  useCreateBaseDomain,
  useDeleteBaseDomain,
  useGetBaseDomainList,
  useUpdateBaseDomain,
} from "@/hooks/api/use-domain"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { dnsLabel, dnsTone } from "@/lib/domain"
import { applyApiErrors } from "@/lib/form-errors"
import { formatAgo } from "@/lib/format"

/** 253 (hostname) − 63 (one label) − 1 (dot): `BaseDomain.NameMaxLength` in the Api. */
const BASE_DOMAIN_MAX = 189
const SKELETON_ROWS = 3
const COLUMNS = 5
const WILDCARD = "*."

/**
 * Base domains of the workspace's Docker hosts: a wildcard DNS record (`*.apps.example.com`) pointing at a host, so
 * its applications get `<name>.apps.example.com` without a DNS change each time.
 */
export function BaseDomainsTab({ workspaceId }: { workspaceId?: string }) {
  const { data, isLoading, error } = useGetBaseDomainList(workspaceId)
  const update = useUpdateBaseDomain(workspaceId)
  const check = useCheckBaseDomain(workspaceId)
  const remove = useDeleteBaseDomain(workspaceId)
  const [adding, setAdding] = useState(false)
  const [deleting, setDeleting] = useState<BaseDomain | null>(null)
  const items = data?.items ?? []

  return (
    <>
      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <p className="text-xs text-muted-foreground">
          Create a wildcard DNS record for a base domain once; &quot;Generate domain&quot; and the
          Add domain dialog then offer names under it.
        </p>
        {data && (
          <span className="ml-auto font-mono text-xs text-muted-foreground tabular-nums">
            {items.length} {items.length === 1 ? "base domain" : "base domains"}
          </span>
        )}
        <Button className={data ? undefined : "ml-auto"} onClick={() => setAdding(true)}>
          <Icon name="add" data-icon="inline-start" />
          Add base domain
        </Button>
      </div>

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard>
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead className="px-4">Base domain</TableHead>
              <TableHead className="px-4">Docker host</TableHead>
              <TableHead className="px-4">Wildcard DNS</TableHead>
              <TableHead className="px-4">Records to create</TableHead>
              <TableHead className="px-4">
                <span className="sr-only">Actions</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i}>
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <Skeleton className="h-4 w-20" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : items.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-sm space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Globe className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No base domains yet</p>
                    <p className="text-xs">
                      Point <span className="font-mono">*.apps.example.com</span> at a Docker host,
                      then add <span className="font-mono">apps.example.com</span> here.
                    </p>
                    <Button variant="outline" onClick={() => setAdding(true)}>
                      Add base domain
                    </Button>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              items.map((b) => (
                <TableRow key={b.id}>
                  <TableCell className="px-4 py-3 whitespace-normal">
                    <span className="font-mono text-xs font-medium">
                      {WILDCARD}
                      {b.name}
                    </span>
                    {b.isDefault && (
                      <ToneBadge tone="info" className="ml-2">
                        default
                      </ToneBadge>
                    )}
                  </TableCell>
                  <TableCell className="px-4">{b.targetName}</TableCell>
                  <TableCell className="px-4 whitespace-normal">
                    <ToneBadge tone={dnsTone[b.dnsStatus]}>{dnsLabel[b.dnsStatus]}</ToneBadge>
                    {b.dnsAddresses.length > 0 && b.dnsStatus !== "ok" && (
                      <p className="mt-1 font-mono text-xs text-muted-foreground">
                        {b.dnsAddresses.join(", ")}
                      </p>
                    )}
                    {b.dnsCheckedAt && (
                      <p className="mt-1 text-xs text-muted-foreground">
                        checked {formatAgo(b.dnsCheckedAt)}
                      </p>
                    )}
                  </TableCell>
                  <TableCell className="px-4 whitespace-normal">
                    {b.records.length === 0 ? (
                      <span className="text-xs text-muted-foreground">—</span>
                    ) : (
                      b.records.map((r) => (
                        <div
                          key={`${r.type}-${r.name}-${r.value}`}
                          className="font-mono text-xs text-subtle-foreground"
                        >
                          {r.type} {r.name} → {r.value}
                        </div>
                      ))
                    )}
                  </TableCell>
                  <TableCell className="px-2 text-right whitespace-nowrap">
                    {!b.isDefault && (
                      <IconButton
                        icon="makeDefault"
                        label={`Make ${b.name} the default of ${b.targetName}`}
                        loading={update.isPending && update.variables?.id === b.id}
                        onClick={() => update.mutate({ id: b.id, body: { isDefault: true } })}
                      />
                    )}
                    <IconButton
                      icon="refresh"
                      label={`Check the wildcard DNS of ${b.name}`}
                      loading={check.isPending && check.variables === b.id}
                      onClick={() => check.mutate(b.id)}
                    />
                    <IconButton
                      icon="delete"
                      label={`Delete ${b.name}`}
                      tone="danger"
                      onClick={() => setDeleting(b)}
                    />
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {adding && <AddBaseDomainDialog workspaceId={workspaceId} onClose={() => setAdding(false)} />}

      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title={`Delete ${deleting?.name ?? ""}`}
        description="Domains already made from it keep working; the base domain is no longer offered for new ones. Its DNS record stays at your DNS provider."
        confirmText={deleting?.name}
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        onConfirm={() =>
          deleting && remove.mutate(deleting.id, { onSuccess: () => setDeleting(null) })
        }
      />
    </>
  )
}

const schema = z.object({
  name: z
    .string()
    .trim()
    .min(1, "Enter a base domain.")
    .max(BASE_DOMAIN_MAX + WILDCARD.length),
  dockerHostId: z.string().min(1, "Choose a Docker host."),
  isDefault: z.boolean(),
})
type BaseDomainForm = z.infer<typeof schema>
const FIELDS = ["name", "dockerHostId"] as const

function AddBaseDomainDialog({
  workspaceId,
  onClose,
}: {
  workspaceId?: string
  onClose: () => void
}) {
  const hosts = useGetDockerHostList(workspaceId)
  const create = useCreateBaseDomain(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const hostItems = (hosts.data ?? []).map((h) => ({ value: h.id, label: h.name }))
  const form = useForm<BaseDomainForm>({
    resolver: zodResolver(schema),
    values: {
      name: "",
      dockerHostId: hostItems.length === 1 ? hostItems[0].value : "",
      isDefault: false,
    },
    resetOptions: { keepDirtyValues: true },
  })
  const { errors } = form.formState

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    create.mutate(
      { name: values.name, dockerHostId: values.dockerHostId, isDefault: values.isDefault },
      {
        onSuccess: onClose,
        onError: (error) =>
          setApiError(
            applyApiErrors(error, FIELDS, form.setError, {
              codeFields: {
                BASE_DOMAIN_INVALID: "name",
                BASE_DOMAIN_TAKEN: "name",
                DOCKER_HOST_NOT_FOUND: "dockerHostId",
              },
            })
          ),
      }
    )
  })

  return (
    <Dialog open onOpenChange={(open) => !open && !create.isPending && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Add base domain</DialogTitle>
          <DialogDescription>
            Create a wildcard record at your DNS provider (A / AAAA of{" "}
            <span className="font-mono">*.apps.example.com</span> to the Docker host). Each
            application domain under it still gets its own certificate.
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
              <Field data-invalid={Boolean(errors.name)}>
                <FieldLabel htmlFor="base-domain-name">Base domain</FieldLabel>
                <Input
                  id="base-domain-name"
                  maxLength={BASE_DOMAIN_MAX + WILDCARD.length}
                  placeholder="apps.example.com"
                  className="font-mono"
                  aria-invalid={Boolean(errors.name)}
                  {...form.register("name")}
                />
                <FieldDescription>
                  Without <span className="font-mono">*.</span>: applications get{" "}
                  <span className="font-mono">&lt;name&gt;.apps.example.com</span>.
                </FieldDescription>
                <FieldError errors={[errors.name]} />
              </Field>
              <Field data-invalid={Boolean(errors.dockerHostId)}>
                <FieldLabel>Docker host</FieldLabel>
                <Controller
                  control={form.control}
                  name="dockerHostId"
                  render={({ field }) => (
                    <Select
                      items={hostItems}
                      value={field.value || null}
                      onValueChange={(value) => field.onChange(value ?? "")}
                    >
                      <SelectTrigger className="w-full" aria-invalid={Boolean(errors.dockerHostId)}>
                        <SelectValue
                          placeholder={
                            hosts.isLoading
                              ? "Loading…"
                              : hostItems.length === 0
                                ? "No Docker hosts"
                                : "Choose a Docker host"
                          }
                        />
                      </SelectTrigger>
                      <SelectContent>
                        {hostItems.map((h) => (
                          <SelectItem key={h.value} value={h.value}>
                            {h.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  )}
                />
                <FieldError errors={[errors.dockerHostId]} />
              </Field>
              <Controller
                control={form.control}
                name="isDefault"
                render={({ field }) => (
                  <Field orientation="horizontal">
                    <Checkbox
                      id="base-domain-default"
                      checked={field.value}
                      onCheckedChange={(checked) => field.onChange(checked === true)}
                    />
                    <div className="space-y-1">
                      <FieldLabel htmlFor="base-domain-default" className="font-normal">
                        Default of this Docker host
                      </FieldLabel>
                      <FieldDescription>
                        &quot;Generate domain&quot; uses the default. The first base domain of a
                        host is always its default.
                      </FieldDescription>
                    </div>
                  </Field>
                )}
              />
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={create.isPending}>
              {create.isPending && <Spinner data-icon="inline-start" />}
              Add base domain
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
