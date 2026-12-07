import { zodResolver } from "@hookform/resolvers/zod"
import { Link } from "@tanstack/react-router"
import { useState } from "react"
import { useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import type { BaseDomain, InstanceDomain } from "@/@types/models"
import { CertificateStatus } from "@/components/domains/certificate-status"
import { DomainHostnameField, DomainHttpsFields } from "@/components/domains/domain-name-fields"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Field, FieldDescription, FieldGroup, FieldLabel, FieldSet } from "@/components/ui/field"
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
  useDeleteInstanceDomain,
  useGetBaseDomainList,
  useGetInstanceDomain,
  useSetInstanceDomain,
} from "@/hooks/api/use-domain"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import {
  dnsLabel,
  dnsTone,
  HOSTNAME_MAX,
  joinHostname,
  splitHostname,
  routeLabel,
  routeTone,
} from "@/lib/domain"
import { applyApiErrors } from "@/lib/form-errors"

/** Settings → Instance domain: TimeOps itself on a domain through the proxy of the Docker host it runs on. */
export function InstanceDomainCard({ workspaceId }: { workspaceId?: string }) {
  const { data, isLoading, error } = useGetInstanceDomain(workspaceId)
  const remove = useDeleteInstanceDomain(workspaceId)
  const [deleting, setDeleting] = useState(false)
  const [targetId, setTargetId] = useState<string | null>(null)
  const target = targetId ?? data?.target?.id ?? data?.targets[0]?.id ?? null
  const bases = useGetBaseDomainList(workspaceId, target ?? undefined, Boolean(target))
  const domain = data?.domain ?? null
  const url = domain ? `${domain.https ? "https" : "http"}://${domain.hostname}` : null

  return (
    <Card className="max-w-2xl">
      <CardHeader>
        <CardTitle>Instance domain</CardTitle>
        <CardDescription>
          Open TimeOps on a domain with HTTPS, through the proxy of the Docker host it runs on.
          TimeOps stays reachable on its port as well.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-5">
        {error ? (
          <ErrorBanner code={getErrorCode(error) ?? null} message={getErrorMessage(error)} />
        ) : isLoading || !data ? (
          <Skeleton className="h-40 w-full rounded-xl" />
        ) : (
          <>
            {domain && url && (
              <div className="space-y-2 rounded-lg border p-3">
                <div className="flex flex-wrap items-center gap-2">
                  <a
                    href={url}
                    target="_blank"
                    rel="noreferrer"
                    className="font-mono text-sm hover:underline"
                  >
                    {url}
                  </a>
                  <ToneBadge tone={routeTone[domain.routeStatus]}>
                    {routeLabel[domain.routeStatus]}
                  </ToneBadge>
                  <ToneBadge tone={dnsTone[domain.dnsStatus]}>
                    {dnsLabel[domain.dnsStatus]}
                  </ToneBadge>
                  {domain.https && <CertificateStatus cert={domain} />}
                  <Button
                    variant="outline"
                    size="sm"
                    className="ml-auto"
                    onClick={() => setDeleting(true)}
                  >
                    Remove
                  </Button>
                </div>
                {domain.routeError && (
                  <p className="text-xs text-destructive">{domain.routeError}</p>
                )}
                {data.target && (
                  <p className="text-xs text-muted-foreground">
                    Through the proxy of {data.target.name}.
                  </p>
                )}
              </div>
            )}
            {data.targets.length === 0 ? (
              <p className="text-sm text-subtle-foreground">
                No Docker host with a proxy yet. Add the server TimeOps runs on (Servers), add it as
                a Docker host and install its proxy on the{" "}
                <Link to="/docker-hosts" className="underline">
                  Docker hosts
                </Link>{" "}
                page, then come back.
              </p>
            ) : (
              <>
                <Field>
                  <FieldLabel>Proxy</FieldLabel>
                  <Select
                    items={data.targets.map((t) => ({ value: t.id, label: t.name }))}
                    value={target}
                    onValueChange={(value) => value && setTargetId(value)}
                  >
                    <SelectTrigger className="w-full" aria-label="Proxy">
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      {data.targets.map((t) => (
                        <SelectItem key={t.id} value={t.id}>
                          {t.name}
                          {t.publicIpv4 && (
                            <span className="font-mono text-muted-foreground">{t.publicIpv4}</span>
                          )}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <FieldDescription>
                    The Docker host TimeOps runs on (installed with install.sh). Saving checks that
                    TimeOps runs there.
                  </FieldDescription>
                </Field>
                {target && (bases.isSuccess || bases.isError) ? (
                  // Keyed by the proxy: its base domains decide the form's suffix.
                  <InstanceDomainForm
                    key={target}
                    workspaceId={workspaceId}
                    targetId={target}
                    state={data}
                    baseDomains={bases.data?.items ?? []}
                  />
                ) : (
                  <Skeleton className="h-24 w-full rounded-xl" />
                )}
              </>
            )}
          </>
        )}
      </CardContent>
      <ConfirmDialog
        open={deleting}
        onOpenChange={setDeleting}
        destructive
        title={`Remove ${domain?.hostname ?? "the domain"}`}
        description="The proxy stops routing this domain to TimeOps within seconds. TimeOps keeps running and stays reachable on its port; the DNS record stays at your DNS provider."
        confirmLabel="Remove"
        pendingLabel="Removing…"
        isPending={remove.isPending}
        confirmText={domain?.hostname}
        onConfirm={() => remove.mutate(undefined, { onSuccess: () => setDeleting(false) })}
      />
    </Card>
  )
}

const schema = z.object({
  hostname: z.string().trim().min(1, "Enter a domain.").max(HOSTNAME_MAX),
  suffix: z.string(),
  https: z.boolean(),
  hsts: z.boolean(),
})
type InstanceDomainForm = z.infer<typeof schema>
const FIELDS = ["hostname"] as const

function InstanceDomainForm({
  workspaceId,
  targetId,
  state,
  baseDomains,
}: {
  workspaceId?: string
  targetId: string
  state: InstanceDomain
  baseDomains: BaseDomain[]
}) {
  const save = useSetInstanceDomain(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<{ code: string | null; message: string } | null>(null)
  // The current domain fills the form only on its own proxy; another proxy starts empty (saving moves it).
  const current = state.target?.id === targetId ? state.domain : null
  const form = useForm<InstanceDomainForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      ...splitHostname(current?.hostname, baseDomains),
      https: current?.https ?? true,
      hsts: current?.hsts ?? false,
    },
  })
  const { errors } = form.formState
  const suffix = useWatch({ control: form.control, name: "suffix" })
  const https = useWatch({ control: form.control, name: "https" })
  const hsts = useWatch({ control: form.control, name: "hsts" })

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    save.mutate(
      {
        targetKind: "docker_host",
        targetId,
        hostname: joinHostname(values.hostname, values.suffix),
        https: values.https,
        hsts: values.https && values.hsts,
      },
      {
        onError: (error) => {
          const message = applyApiErrors(error, FIELDS, form.setError, {
            codeFields: { DOMAIN_INVALID: "hostname", DOMAIN_TAKEN: "hostname" },
          })
          if (message) setApiError({ code: getErrorCode(error) ?? null, message })
        },
      }
    )
  })

  return (
    <form onSubmit={onSubmit} noValidate className="space-y-4">
      {apiError && <ErrorBanner code={apiError.code} message={apiError.message} />}
      <FieldSet disabled={save.isPending}>
        <FieldGroup className="gap-4">
          <DomainHostnameField
            id="instance-domain-hostname"
            example="timeops"
            baseDomains={baseDomains}
            suffix={suffix}
            onSuffixChange={(value) => form.setValue("suffix", value)}
            input={form.register("hostname")}
            error={errors.hostname}
          />
          <DomainHttpsFields
            idPrefix="instance-domain"
            https={https}
            hsts={hsts}
            onHttpsChange={(value) => form.setValue("https", value)}
            onHstsChange={(value) => form.setValue("hsts", value)}
          />
        </FieldGroup>
      </FieldSet>
      <Button type="submit" disabled={save.isPending}>
        {save.isPending && <Spinner data-icon="inline-start" />}
        {current ? "Save" : state.domain ? "Move here" : "Add domain"}
      </Button>
    </form>
  )
}
