import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Link } from "@tanstack/react-router"
import { Controller, useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import type { BaseDomain, DockerDomain, DockerProxyState } from "@/@types/models"
import { CertificateStatus } from "@/components/domains/certificate-status"
import { dnsLabel, dnsTone, routeLabel, routeTone } from "@/lib/domain"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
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
import {
  useCheckDockerDomains,
  useDeleteDockerDomain,
  useGenerateDockerDomain,
  useGetDockerDnsEntries,
  useGetDockerDomainList,
  useSaveDockerDomain,
  useSyncDockerDomains,
} from "@/hooks/api/use-docker"
import { useGetBaseDomainList } from "@/hooks/api/use-domain"
import { useCopy } from "@/hooks/use-copy"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { applyApiErrors } from "@/lib/form-errors"
import { formatAgo } from "@/lib/format"

const COLUMNS = 6
/** Same limits as the Api (`Hostname.MaxLength`, `DockerAppDomain.PathMaxLength`). */
const HOSTNAME_MAX = 253
const PATH_MAX = 200
const PORT_MAX = 65535
const NO_REDIRECT = "none"
/** The hostname suffix choice meaning "type the whole hostname". */
const CUSTOM_SUFFIX = "custom"

const proxyText: Record<DockerProxyState["status"], string> = {
  not_installed:
    "No proxy on this Docker host: domains are saved but not served. Install it on the Docker hosts page.",
  running: "",
  stopped: "The proxy of this Docker host is stopped: domains are not served until it runs.",
  unhealthy: "The proxy of this Docker host is unhealthy.",
}

const domainUrl = (d: DockerDomain) =>
  `${d.https ? "https" : "http"}://${d.hostname}${d.path === "/" ? "" : d.path}`

/** The Domains tab of a Docker app: saved at once, applied to the host's proxy by the route sync (never an app run). */
export function DockerDomainsTab({
  workspaceId,
  appId,
  appName,
  dockerHostId,
}: {
  workspaceId?: string
  appId: string
  appName: string
  dockerHostId: string
}) {
  const { data, isLoading, error } = useGetDockerDomainList(workspaceId, appId)
  // Loaded with the tab so the dialog opens with the suffixes ready (default first).
  const baseDomains = useGetBaseDomainList(workspaceId, dockerHostId).data?.items ?? []
  const generate = useGenerateDockerDomain(workspaceId, { meta: { skipErrorToast: true } })
  const sync = useSyncDockerDomains(workspaceId)
  const check = useCheckDockerDomains(workspaceId)
  const remove = useDeleteDockerDomain(workspaceId)
  const [editing, setEditing] = useState<DockerDomain | "new" | null>(null)
  const [deleting, setDeleting] = useState<DockerDomain | null>(null)
  const [dnsOpen, setDnsOpen] = useState(false)
  const [generateError, setGenerateError] = useState<{
    code: string | null
    message: string
  } | null>(null)

  if (isLoading || !data)
    return error ? (
      <ErrorBanner code={getErrorCode(error) ?? null} message={getErrorMessage(error)} />
    ) : (
      <Skeleton className="h-40 w-full rounded-xl" />
    )

  // The host's proxy routes the other applications' domains; it has none of its own (DOMAIN_PROXY_APP).
  if (data.proxy.appId === appId)
    return (
      <div className="rounded-xl border bg-card px-4 py-10 text-center text-xs whitespace-normal text-muted-foreground">
        <p className="text-sm font-semibold text-foreground">
          This is the Docker host&apos;s proxy
        </p>
        <p className="mx-auto mt-1 max-w-md">
          It routes the domains of the other applications on this host and has no domains of its
          own. Add a domain on an application&apos;s Domains tab; every domain of the workspace is
          listed under{" "}
          <Link to="/domains" className="font-medium text-foreground hover:underline">
            Networking → Domains
          </Link>
          .
        </p>
      </div>
    )

  const full = data.domains.length >= data.maxDomains
  // "Generate" uses the host's default base domain (listed first), else a test domain on sslip.io.
  const defaultBase = baseDomains.find((b) => b.isDefault)
  const proxyWarning = proxyText[data.proxy.status]
  const byId = new Map(data.domains.map((d) => [d.id, d]))

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-xs text-muted-foreground">
          {data.domains.length}/{data.maxDomains} domains · public address{" "}
          <span className="font-mono text-subtle-foreground">
            {[data.publicIpv4, data.publicIpv6].filter(Boolean).join(", ") || "not known"}
          </span>
        </p>
        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            disabled={check.isPending || data.domains.length === 0}
            onClick={() => check.mutate({ appId })}
          >
            <Icon
              name="refresh"
              data-icon="inline-start"
              className={check.isPending ? "animate-spin" : undefined}
            />
            Recheck
          </Button>
          <Button
            variant="outline"
            size="sm"
            disabled={data.domains.length === 0}
            onClick={() => setDnsOpen(true)}
          >
            <Icon name="viewYaml" data-icon="inline-start" />
            DNS records
          </Button>
          <Button
            variant="outline"
            size="sm"
            disabled={sync.isPending || data.domains.length === 0}
            onClick={() => sync.mutate(appId)}
          >
            <Icon name="apply" data-icon="inline-start" />
            Sync routes
          </Button>
          <Button
            variant="outline"
            size="sm"
            disabled={generate.isPending || full}
            onClick={() => {
              setGenerateError(null)
              generate.mutate(appId, {
                onError: (e) =>
                  setGenerateError({ code: getErrorCode(e) ?? null, message: getErrorMessage(e) }),
              })
            }}
          >
            {generate.isPending ? (
              <Spinner data-icon="inline-start" />
            ) : (
              <Icon name="add" data-icon="inline-start" />
            )}
            {defaultBase ? "Generate domain" : "Generate test domain"}
          </Button>
          <Button size="sm" disabled={full} onClick={() => setEditing("new")}>
            <Icon name="add" data-icon="inline-start" />
            Add domain
          </Button>
        </div>
      </div>

      {proxyWarning && <ErrorBanner tone="warning" title="Proxy" message={proxyWarning} />}
      {generateError && (
        <ErrorBanner
          title="No domain generated"
          code={generateError.code}
          message={generateError.message}
          onDismiss={() => setGenerateError(null)}
        />
      )}

      <div className="overflow-hidden rounded-xl border bg-card">
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead className="px-4">Domain</TableHead>
              <TableHead className="px-4">Target</TableHead>
              <TableHead className="px-4">Route</TableHead>
              <TableHead className="px-4">DNS</TableHead>
              <TableHead className="px-4">Certificate</TableHead>
              <TableHead className="w-32 px-2">
                <span className="sr-only">Actions</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {data.domains.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell
                  colSpan={COLUMNS}
                  className="px-4 py-10 text-center text-xs whitespace-normal text-muted-foreground"
                >
                  {defaultBase
                    ? `No domains. Add one, or generate ${appName}.${defaultBase.name} from the default base domain.`
                    : "No domains. Add one (point its DNS record to this Docker host) or generate a test domain on sslip.io."}
                </TableCell>
              </TableRow>
            ) : (
              data.domains.map((d) => {
                const target = d.redirectToId ? byId.get(d.redirectToId) : undefined
                return (
                  <TableRow key={d.id}>
                    <TableCell className="px-4 py-3 whitespace-normal">
                      <a
                        href={domainUrl(d)}
                        target="_blank"
                        rel="noreferrer"
                        className="font-mono text-xs font-medium hover:underline"
                      >
                        {d.hostname}
                        {d.path !== "/" && <span className="text-subtle-foreground">{d.path}</span>}
                      </a>
                      {d.generated && (
                        <ToneBadge tone="muted" className="ml-2">
                          generated
                        </ToneBadge>
                      )}
                      {d.hsts && (
                        <ToneBadge tone="muted" className="ml-2">
                          HSTS
                        </ToneBadge>
                      )}
                      {d.warnings.map((w) => (
                        <p key={w} className="mt-1 text-xs text-warning">
                          {w}
                        </p>
                      ))}
                    </TableCell>
                    <TableCell className="px-4 font-mono text-xs text-subtle-foreground">
                      {target ? (
                        <>→ {target.hostname}</>
                      ) : (
                        <>
                          {d.service}:{d.port}
                          {d.stripPath && d.path !== "/" && (
                            <span className="ml-1 text-muted-foreground">(strip)</span>
                          )}
                        </>
                      )}
                    </TableCell>
                    <TableCell className="px-4 whitespace-normal">
                      <ToneBadge tone={routeTone[d.routeStatus]}>
                        {routeLabel[d.routeStatus]}
                      </ToneBadge>
                      {d.routeError && (
                        <p className="mt-1 max-w-72 text-xs text-destructive">{d.routeError}</p>
                      )}
                      {d.routeSyncedAt && !d.routeError && (
                        <p className="mt-1 text-xs text-muted-foreground">
                          synced {formatAgo(d.routeSyncedAt)}
                        </p>
                      )}
                    </TableCell>
                    <TableCell className="px-4 whitespace-normal">
                      <ToneBadge tone={dnsTone[d.dnsStatus]}>{dnsLabel[d.dnsStatus]}</ToneBadge>
                      {d.dnsAddresses.length > 0 && d.dnsStatus !== "ok" && (
                        <p className="mt-1 font-mono text-xs text-muted-foreground">
                          {d.dnsAddresses.join(", ")}
                        </p>
                      )}
                    </TableCell>
                    <TableCell className="px-4 whitespace-normal">
                      <CertificateStatus cert={d} />
                    </TableCell>
                    <TableCell className="px-2 text-right">
                      <IconButton
                        icon="refresh"
                        label={`Check DNS and certificate of ${d.hostname}`}
                        loading={check.isPending && check.variables?.domainId === d.id}
                        onClick={() => check.mutate({ appId, domainId: d.id })}
                      />
                      <IconButton
                        icon="edit"
                        label={`Edit ${d.hostname}`}
                        onClick={() => setEditing(d)}
                      />
                      <IconButton
                        icon="delete"
                        label={`Delete ${d.hostname}`}
                        tone="danger"
                        onClick={() => setDeleting(d)}
                      />
                    </TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </div>

      {editing !== null && (
        <DomainDialog
          workspaceId={workspaceId}
          appId={appId}
          appName={appName}
          domain={editing === "new" ? null : editing}
          domains={data.domains}
          services={data.services}
          baseDomains={baseDomains}
          onClose={() => setEditing(null)}
        />
      )}
      <DnsEntriesDialog
        open={dnsOpen}
        onOpenChange={setDnsOpen}
        workspaceId={workspaceId}
        appId={appId}
      />
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title={`Delete ${deleting?.hostname ?? ""}`}
        description="The proxy stops routing this domain within seconds. The application keeps running; its DNS record stays at your DNS provider."
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        onConfirm={() =>
          deleting &&
          remove.mutate({ appId, domainId: deleting.id }, { onSuccess: () => setDeleting(null) })
        }
      />
    </div>
  )
}

const schema = z.object({
  hostname: z.string().trim().min(1, "Enter a domain.").max(HOSTNAME_MAX),
  suffix: z.string(),
  path: z
    .string()
    .trim()
    .max(PATH_MAX)
    .refine((p) => p === "" || p.startsWith("/"), "Start the path with /."),
  stripPath: z.boolean(),
  service: z.string().min(1, "Choose a service."),
  port: z
    .string()
    .trim()
    .refine(
      (p) => p === "" || (/^\d+$/.test(p) && Number(p) >= 1 && Number(p) <= PORT_MAX),
      "A port is 1–65535."
    ),
  https: z.boolean(),
  hsts: z.boolean(),
  redirectToId: z.string(),
})
type DomainForm = z.infer<typeof schema>
const FIELDS = ["hostname", "path", "service", "port", "redirectToId"] as const

function DomainDialog({
  workspaceId,
  appId,
  appName,
  domain,
  domains,
  services,
  baseDomains,
  onClose,
}: {
  workspaceId?: string
  appId: string
  appName: string
  domain: DockerDomain | null
  domains: DockerDomain[]
  services: string[]
  baseDomains: BaseDomain[]
  onClose: () => void
}) {
  const save = useSaveDockerDomain(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<DomainForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      ...splitHostname(domain?.hostname, baseDomains),
      path: domain && domain.path !== "/" ? domain.path : "",
      stripPath: domain?.stripPath ?? false,
      service: domain?.service ?? services[0] ?? "",
      port: domain ? String(domain.port) : "",
      https: domain?.https ?? true,
      hsts: domain?.hsts ?? false,
      redirectToId: domain?.redirectToId ?? NO_REDIRECT,
    },
  })
  const { errors } = form.formState
  const path = useWatch({ control: form.control, name: "path" })
  const redirecting = useWatch({ control: form.control, name: "redirectToId" }) !== NO_REDIRECT
  const https = useWatch({ control: form.control, name: "https" })
  const suffix = useWatch({ control: form.control, name: "suffix" })
  const suffixItems = [
    ...baseDomains.map((b) => ({ value: b.name, label: `.${b.name}` })),
    { value: CUSTOM_SUFFIX, label: "Custom domain" },
  ]
  // A redirect points to a domain that is not itself a redirect (no chains).
  const targets = domains.filter((d) => d.id !== domain?.id && !d.redirectToId)
  const redirectItems = [
    { value: NO_REDIRECT, label: "No redirect: serve the application" },
    ...targets.map((d) => ({
      value: d.id,
      label: `Redirect to ${d.hostname}${d.path === "/" ? "" : d.path}`,
    })),
  ]

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    save.mutate(
      {
        appId,
        domainId: domain?.id,
        request: {
          hostname:
            values.suffix === CUSTOM_SUFFIX
              ? values.hostname
              : `${values.hostname}.${values.suffix}`,
          path: values.path || null,
          stripPath: values.stripPath,
          service: values.service,
          port: values.port ? Number(values.port) : null,
          https: values.https,
          hsts: values.https && values.hsts,
          redirectToId: values.redirectToId === NO_REDIRECT ? null : values.redirectToId,
        },
      },
      {
        onSuccess: onClose,
        onError: (error) =>
          setApiError(
            applyApiErrors(error, FIELDS, form.setError, {
              codeFields: {
                DOMAIN_INVALID: "hostname",
                DOMAIN_TAKEN: "hostname",
                DOMAIN_SERVICE_UNKNOWN: "service",
                DOMAIN_REDIRECT_INVALID: "redirectToId",
              },
            })
          ),
      }
    )
  })

  return (
    <Dialog open onOpenChange={(open) => !open && !save.isPending && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>{domain ? `Edit ${domain.hostname}` : "Add domain"}</DialogTitle>
          <DialogDescription>
            The proxy of this Docker host routes the domain to a service of {appName}. Saved at
            once: no run, no restart of the application.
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
          <FieldSet disabled={save.isPending}>
            <FieldGroup className="gap-4">
              <Field data-invalid={Boolean(errors.hostname)}>
                <FieldLabel htmlFor="domain-hostname">Domain</FieldLabel>
                <div className="flex gap-2">
                  <Input
                    id="domain-hostname"
                    maxLength={HOSTNAME_MAX}
                    placeholder={suffix === CUSTOM_SUFFIX ? "shop.example.com" : "shop"}
                    className="min-w-0 flex-1 font-mono"
                    aria-invalid={Boolean(errors.hostname)}
                    {...form.register("hostname")}
                  />
                  {baseDomains.length > 0 && (
                    <Controller
                      control={form.control}
                      name="suffix"
                      render={({ field }) => (
                        <Select
                          items={suffixItems}
                          value={field.value}
                          onValueChange={(value) => field.onChange(value ?? CUSTOM_SUFFIX)}
                        >
                          <SelectTrigger className="w-52 font-mono" aria-label="Base domain">
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            {suffixItems.map((item) => (
                              <SelectItem
                                key={item.value}
                                value={item.value}
                                className={item.value === CUSTOM_SUFFIX ? undefined : "font-mono"}
                              >
                                {item.label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      )}
                    />
                  )}
                </div>
                <FieldDescription>
                  {suffix === CUSTOM_SUFFIX
                    ? "A hostname only (no https://). Create its DNS record (A / AAAA) to this Docker host."
                    : "A name under the base domain: its wildcard DNS record already points here."}
                </FieldDescription>
                <FieldError errors={[errors.hostname]} />
              </Field>
              <Field data-invalid={Boolean(errors.redirectToId)}>
                <FieldLabel>Action</FieldLabel>
                <Controller
                  control={form.control}
                  name="redirectToId"
                  render={({ field }) => (
                    <Select
                      items={redirectItems}
                      value={field.value}
                      onValueChange={(value) => field.onChange(value ?? NO_REDIRECT)}
                    >
                      <SelectTrigger className="w-full">
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        {redirectItems.map((item) => (
                          <SelectItem key={item.value} value={item.value}>
                            {item.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  )}
                />
                <FieldError errors={[errors.redirectToId]} />
              </Field>
              <div className="grid grid-cols-2 gap-4">
                <Field data-invalid={Boolean(errors.service)}>
                  <FieldLabel>Service</FieldLabel>
                  <Controller
                    control={form.control}
                    name="service"
                    render={({ field }) => (
                      <Select
                        items={services.map((s) => ({ value: s, label: s }))}
                        value={field.value || null}
                        onValueChange={(value) => field.onChange(value ?? "")}
                      >
                        <SelectTrigger className="w-full" aria-invalid={Boolean(errors.service)}>
                          <SelectValue placeholder="Choose a service" />
                        </SelectTrigger>
                        <SelectContent>
                          {services.map((s) => (
                            <SelectItem key={s} value={s}>
                              {s}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    )}
                  />
                  <FieldError errors={[errors.service]} />
                </Field>
                <Field data-invalid={Boolean(errors.port)}>
                  <FieldLabel htmlFor="domain-port">Container port</FieldLabel>
                  <Input
                    id="domain-port"
                    inputMode="numeric"
                    placeholder="Default"
                    className="font-mono"
                    disabled={redirecting}
                    aria-invalid={Boolean(errors.port)}
                    {...form.register("port")}
                  />
                  <FieldError errors={[errors.port]} />
                </Field>
              </div>
              <Field data-invalid={Boolean(errors.path)}>
                <FieldLabel htmlFor="domain-path">Path</FieldLabel>
                <Input
                  id="domain-path"
                  maxLength={PATH_MAX}
                  placeholder="/"
                  className="font-mono"
                  aria-invalid={Boolean(errors.path)}
                  {...form.register("path")}
                />
                <FieldError errors={[errors.path]} />
              </Field>
              <Controller
                control={form.control}
                name="stripPath"
                render={({ field }) => (
                  <Field orientation="horizontal">
                    <Checkbox
                      id="domain-strip"
                      checked={field.value}
                      disabled={!path || path === "/" || redirecting}
                      onCheckedChange={(checked) => field.onChange(checked === true)}
                    />
                    <FieldLabel htmlFor="domain-strip" className="font-normal">
                      Strip the path before forwarding
                    </FieldLabel>
                  </Field>
                )}
              />
              <Controller
                control={form.control}
                name="https"
                render={({ field }) => (
                  <Field orientation="horizontal">
                    <Checkbox
                      id="domain-https"
                      checked={field.value}
                      onCheckedChange={(checked) => field.onChange(checked === true)}
                    />
                    <FieldLabel htmlFor="domain-https" className="font-normal">
                      HTTPS with a Let&apos;s Encrypt certificate (HTTP redirects to HTTPS)
                    </FieldLabel>
                  </Field>
                )}
              />
              <Controller
                control={form.control}
                name="hsts"
                render={({ field }) => (
                  <Field orientation="horizontal">
                    <Checkbox
                      id="domain-hsts"
                      checked={https && field.value}
                      disabled={!https}
                      onCheckedChange={(checked) => field.onChange(checked === true)}
                    />
                    <div className="space-y-1">
                      <FieldLabel htmlFor="domain-hsts" className="font-normal">
                        Tell browsers to always use HTTPS (HSTS, one year)
                      </FieldLabel>
                      <FieldDescription>
                        Turn on once the certificate is issued. Browsers that visited keep using
                        HTTPS for a year, even if you turn HTTPS off, and refuse a broken
                        certificate.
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
            <Button type="submit" disabled={save.isPending}>
              {save.isPending && <Spinner data-icon="inline-start" />}
              {domain ? "Save" : "Add domain"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

/**
 * The form's hostname and suffix: a name directly under a base domain of the host is split into the label and that
 * base domain; anything else is a custom domain. A new domain starts on the default base domain (listed first).
 */
function splitHostname(hostname: string | undefined, baseDomains: BaseDomain[]) {
  if (hostname === undefined) return { hostname: "", suffix: baseDomains[0]?.name ?? CUSTOM_SUFFIX }
  for (const b of baseDomains) {
    const label = hostname.endsWith(`.${b.name}`) ? hostname.slice(0, -b.name.length - 1) : ""
    if (label && !label.includes(".")) return { hostname: label, suffix: b.name }
  }
  return { hostname, suffix: CUSTOM_SUFFIX }
}

/** The records still missing at the DNS provider, as a table and as a BIND zone snippet to paste. */
function DnsEntriesDialog({
  open,
  onOpenChange,
  workspaceId,
  appId,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  appId: string
}) {
  const { data, isLoading, error } = useGetDockerDnsEntries(workspaceId, appId, open)
  const { copied, copy } = useCopy()
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>DNS records</DialogTitle>
          <DialogDescription>
            Create these records at your DNS provider. Domains whose DNS already points here are not
            listed.
          </DialogDescription>
        </DialogHeader>
        {error ? (
          <ErrorBanner code={getErrorCode(error) ?? null} message={getErrorMessage(error)} />
        ) : isLoading || !data ? (
          <Skeleton className="h-24 w-full" />
        ) : (
          <div className="space-y-3">
            {data.hint && <ErrorBanner tone="warning" message={data.hint} />}
            {data.records.length === 0 ? (
              <p className="text-xs text-muted-foreground">Nothing to create.</p>
            ) : (
              <>
                <div className="overflow-hidden rounded-lg border">
                  <Table>
                    <TableHeader>
                      <TableRow>
                        <TableHead className="px-3">Type</TableHead>
                        <TableHead className="px-3">Name</TableHead>
                        <TableHead className="px-3">Value</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {data.records.map((r) => (
                        <TableRow key={`${r.type}-${r.name}-${r.value}`}>
                          <TableCell className="px-3 font-mono text-xs">{r.type}</TableCell>
                          <TableCell className="px-3 font-mono text-xs">{r.name}</TableCell>
                          <TableCell className="px-3 font-mono text-xs">{r.value}</TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                </div>
                <div className="relative">
                  <pre className="overflow-x-auto rounded-lg border bg-muted/40 p-3 pr-12 font-mono text-xs">
                    {data.bind}
                  </pre>
                  <IconButton
                    icon={copied ? "copied" : "copy"}
                    label="Copy zone records"
                    className="absolute top-1.5 right-1.5"
                    onClick={() => copy(data.bind)}
                  />
                </div>
              </>
            )}
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
