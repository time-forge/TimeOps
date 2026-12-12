import { useState } from "react"
import { Link, useNavigate } from "@tanstack/react-router"

import type { DockerHost, DockerProxyStatus } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Icon } from "@/components/shared/icons"
import { ToneBadge, type Tone } from "@/components/shared/status"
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
import { Field, FieldDescription, FieldGroup, FieldLabel, FieldSet } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Skeleton } from "@/components/ui/skeleton"
import { Spinner } from "@/components/ui/spinner"
import {
  useDetectDockerHostAddresses,
  useGetDockerProxy,
  useInstallDockerProxy,
  useSetDockerHostAddresses,
  useSetDockerProxyCa,
  useStartDockerAppRun,
} from "@/hooks/api/use-docker"
import { useGetBaseDomainList } from "@/hooks/api/use-domain"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"

const EMAIL_MAX = 254
const IPV4 = /^(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(\.(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3}$/
const IPV6 = /^[0-9a-f:.]+$/i

/** The server's SSH address when it is an IP literal (a hostname gives nothing): the suggested public address. */
function serverAddresses(serverHost: string | null | undefined): { v4: string; v6: string } {
  const text = (serverHost ?? "").trim().replace(/^\[(.*)\]$/, "$1")
  if (IPV4.test(text)) return { v4: text, v6: "" }
  if (text.includes(":") && IPV6.test(text)) return { v4: "", v6: text }
  return { v4: "", v6: "" }
}

const statusTone: Record<DockerProxyStatus, Tone> = {
  not_installed: "muted",
  running: "success",
  stopped: "warning",
  unhealthy: "danger",
}
const statusLabel: Record<DockerProxyStatus, string> = {
  not_installed: "no proxy",
  running: "proxy running",
  stopped: "proxy stopped",
  unhealthy: "proxy unhealthy",
}

/** The proxy column of the Docker hosts list: state and domain count (the row's menu opens the proxy dialog). */
export function DockerProxyCell({ workspaceId, host }: { workspaceId?: string; host: DockerHost }) {
  const { data, isLoading } = useGetDockerProxy(workspaceId, host.id)
  if (isLoading || !data) return <Skeleton className="h-5 w-24" />
  return (
    <div className="flex items-center gap-2">
      <ToneBadge tone={statusTone[data.state.status]}>{statusLabel[data.state.status]}</ToneBadge>
      {data.domainCount > 0 && (
        <span className="text-xs text-muted-foreground">{data.domainCount} domains</span>
      )}
    </div>
  )
}

type Failure = { code: string | null; message: string }
const failure = (e: unknown): Failure => ({
  code: getErrorCode(e) ?? null,
  message: getErrorMessage(e),
})

/**
 * The host's proxy (a Traefik system app routing the domains of its Docker apps on ports 80 / 443) and the public
 * addresses DNS records point to. Installing starts an apply run of the proxy app; a proxy that is installed but stopped
 * or unhealthy (e.g. its server was reinstalled) is applied again from here with an ordinary apply run.
 */
export function DockerProxyDialog({
  workspaceId,
  host,
  onClose,
}: {
  workspaceId?: string
  host: DockerHost
  onClose: () => void
}) {
  const navigate = useNavigate()
  const { data } = useGetDockerProxy(workspaceId, host.id)
  const baseDomains = useGetBaseDomainList(workspaceId, host.id).data?.items
  const install = useInstallDockerProxy(workspaceId, { meta: { skipErrorToast: true } })
  const setAddresses = useSetDockerHostAddresses(workspaceId, { meta: { skipErrorToast: true } })
  const detect = useDetectDockerHostAddresses(workspaceId, { meta: { skipErrorToast: true } })
  const setCa = useSetDockerProxyCa(workspaceId, { meta: { skipErrorToast: true } })
  const apply = useStartDockerAppRun(workspaceId, { meta: { skipErrorToast: true } })
  const [switchingCa, setSwitchingCa] = useState(false)
  const [applying, setApplying] = useState(false)
  const [email, setEmail] = useState("")
  const [staging, setStaging] = useState(false)
  const [ipv4, setIpv4] = useState<string | null>(null)
  const [ipv6, setIpv6] = useState<string | null>(null)
  const [error, setError] = useState<Failure | null>(null)

  if (!data) return null
  const installed = data.state.status !== "not_installed"
  const savedV4 = data.publicIpv4 ?? ""
  const savedV6 = data.publicIpv6 ?? ""
  // No saved address yet: suggest the server's address (when it is an IP), unsaved until Save addresses or Install.
  const suggested = savedV4 || savedV6 ? { v4: "", v6: "" } : serverAddresses(host.serverHost)
  const v4 = ipv4 ?? (savedV4 || suggested.v4)
  const v6 = ipv6 ?? (savedV6 || suggested.v6)
  const addressesChanged = v4.trim() !== savedV4 || v6.trim() !== savedV6
  const fromServer = ipv4 === null && ipv6 === null && (suggested.v4 !== "" || suggested.v6 !== "")
  const busy =
    install.isPending ||
    setAddresses.isPending ||
    detect.isPending ||
    setCa.isPending ||
    apply.isPending
  const canApply =
    (data.state.status === "stopped" || data.state.status === "unhealthy") && !!data.state.appId

  const saveAddresses = (then?: () => void) => {
    setError(null)
    setAddresses.mutate(
      {
        hostId: host.id,
        request: { publicIpv4: v4.trim() || null, publicIpv6: v6.trim() || null },
      },
      {
        onSuccess: () => {
          setIpv4(null)
          setIpv6(null)
          then?.()
        },
        onError: (e) => setError(failure(e)),
      }
    )
  }
  const detectAddresses = () => {
    setError(null)
    detect.mutate(host.id, {
      onSuccess: () => {
        setIpv4(null)
        setIpv6(null)
      },
      onError: (e) => setError(failure(e)),
    })
  }
  // Unsaved addresses are saved first; left empty, the install detects them from the host.
  const installProxy = () => (addressesChanged ? saveAddresses(startInstall) : startInstall())
  const startInstall = () => {
    setError(null)
    install.mutate(
      { hostId: host.id, request: { acmeEmail: email.trim() || null, staging, version: null } },
      {
        onSuccess: (result) =>
          void navigate({
            to: "/docker-apps/$appId",
            params: { appId: result.appId },
            search: { tab: "runs", run: result.runId },
          }),
        onError: (e) => setError(failure(e)),
      }
    )
  }

  const applyProxy = () => {
    const appId = data.state.appId
    if (!appId) return
    setError(null)
    apply.mutate(
      { appId, request: { mode: "apply" } },
      {
        onSuccess: (run) => {
          setApplying(false)
          void navigate({
            to: "/docker-apps/$appId",
            params: { appId },
            search: { tab: "runs", run: run.id },
          })
        },
        onError: (e) => {
          setApplying(false)
          setError(failure(e))
        },
      }
    )
  }

  const switchCa = () => {
    setError(null)
    setCa.mutate(
      { hostId: host.id, request: { staging: !data.staging } },
      {
        onSuccess: (result) => {
          setSwitchingCa(false)
          if (result.runId && data.state.appId)
            void navigate({
              to: "/docker-apps/$appId",
              params: { appId: data.state.appId },
              search: { tab: "runs", run: result.runId },
            })
        },
        onError: (e) => {
          setSwitchingCa(false)
          setError(failure(e))
        },
      }
    )
  }

  return (
    <Dialog open onOpenChange={(next) => !next && !busy && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Proxy of {host.name}</DialogTitle>
          <DialogDescription>
            A Traefik container on ports 80 and 443 routes the domains of this host&apos;s Docker
            apps and gets their Let&apos;s Encrypt certificates. It reads its routes from files
            TimeOps writes; it never gets the Docker socket.
          </DialogDescription>
        </DialogHeader>
        {error && (
          <ErrorBanner
            title={
              error.code === "DOCKER_PROXY_PORTS_TAKEN" ? "Ports 80 / 443 are taken" : undefined
            }
            code={error.code}
            message={error.message}
            onDismiss={() => setError(null)}
          />
        )}
        <FieldSet disabled={busy}>
          <FieldGroup className="gap-4">
            <div className="flex items-center gap-2 text-xs text-muted-foreground">
              <ToneBadge tone={statusTone[data.state.status]}>
                {statusLabel[data.state.status]}
              </ToneBadge>
              {data.state.version && (
                <span className="font-mono">Traefik {data.state.version}</span>
              )}
              {installed && data.staging && <ToneBadge tone="warning">staging CA</ToneBadge>}
              {installed && data.acmeEmail && <span>{data.acmeEmail}</span>}
            </div>

            <div className="grid grid-cols-2 gap-4">
              <Field>
                <FieldLabel htmlFor="proxy-ipv4">Public IPv4</FieldLabel>
                <Input
                  id="proxy-ipv4"
                  className="font-mono"
                  placeholder="203.0.113.10"
                  value={v4}
                  onChange={(e) => setIpv4(e.target.value)}
                />
              </Field>
              <Field>
                <FieldLabel htmlFor="proxy-ipv6">Public IPv6</FieldLabel>
                <Input
                  id="proxy-ipv6"
                  className="font-mono"
                  placeholder="optional"
                  value={v6}
                  onChange={(e) => setIpv6(e.target.value)}
                />
              </Field>
            </div>
            <FieldDescription>
              Where DNS records of the domains must point; used for the DNS check and the generated
              sslip.io domains (when the host has no default base domain).
              {fromServer &&
                " Filled in from the server's address: change it if DNS must point elsewhere (NAT, load balancer)."}
              {!installed &&
                !v4.trim() &&
                !v6.trim() &&
                " Left empty, they are detected from the host when the proxy is installed."}
            </FieldDescription>
            <div className="flex gap-2">
              <Button variant="outline" size="sm" onClick={detectAddresses}>
                {detect.isPending ? (
                  <Spinner data-icon="inline-start" />
                ) : (
                  <Icon name="search" data-icon="inline-start" />
                )}
                Detect from the host
              </Button>
              <Button
                variant="outline"
                size="sm"
                disabled={!addressesChanged}
                onClick={() => saveAddresses()}
              >
                {setAddresses.isPending && <Spinner data-icon="inline-start" />}
                Save addresses
              </Button>
            </div>

            <Field>
              <FieldLabel>Base domains</FieldLabel>
              <div className="text-sm">
                {baseDomains === undefined ? (
                  <Skeleton className="inline-block h-4 w-40 align-middle" />
                ) : baseDomains.length === 0 ? (
                  <span className="text-muted-foreground">None</span>
                ) : (
                  baseDomains.map((b, i) => (
                    <span key={b.id}>
                      {i > 0 && ", "}
                      <span className="font-mono">{b.name}</span>
                      {b.isDefault && <span className="text-muted-foreground"> (default)</span>}
                    </span>
                  ))
                )}
                {" · "}
                <Link
                  to="/domains"
                  search={{ tab: "base" }}
                  className="font-medium hover:underline"
                >
                  Manage
                </Link>
              </div>
            </Field>

            {installed && (
              <Field>
                <FieldLabel>Certificate authority</FieldLabel>
                <div className="flex flex-wrap items-center gap-2">
                  <span className="text-sm">
                    Let&apos;s Encrypt{" "}
                    {data.staging ? "staging (not trusted by browsers)" : "production"}
                  </span>
                  <Button variant="outline" size="sm" onClick={() => setSwitchingCa(true)}>
                    {setCa.isPending && <Spinner data-icon="inline-start" />}
                    Switch to {data.staging ? "production" : "staging"}
                  </Button>
                </div>
              </Field>
            )}

            {!installed && (
              <>
                <Field>
                  <FieldLabel htmlFor="proxy-email">Let&apos;s Encrypt email</FieldLabel>
                  <Input
                    id="proxy-email"
                    type="email"
                    maxLength={EMAIL_MAX}
                    placeholder="optional: expiry notices"
                    value={email}
                    onChange={(e) => setEmail(e.target.value)}
                  />
                </Field>
                <Field orientation="horizontal">
                  <Checkbox
                    id="proxy-staging"
                    checked={staging}
                    onCheckedChange={(checked) => setStaging(checked === true)}
                  />
                  <FieldLabel htmlFor="proxy-staging" className="font-normal">
                    Staging certificates (for tests: browsers do not trust them, no rate limits)
                  </FieldLabel>
                </Field>
              </>
            )}
          </FieldGroup>
        </FieldSet>
        <DialogFooter>
          <Button variant="outline" onClick={onClose} disabled={busy}>
            Close
          </Button>
          {!installed && (
            <Button onClick={installProxy} disabled={busy}>
              {install.isPending && <Spinner data-icon="inline-start" />}
              Install proxy
            </Button>
          )}
          {canApply && (
            <Button onClick={() => setApplying(true)} disabled={busy}>
              {apply.isPending && <Spinner data-icon="inline-start" />}
              Apply proxy
            </Button>
          )}
        </DialogFooter>
      </DialogContent>
      <ConfirmDialog
        open={switchingCa}
        onOpenChange={(next) => !next && !setCa.isPending && setSwitchingCa(false)}
        title={`Switch to Let's Encrypt ${data.staging ? "production" : "staging"}`}
        description={`The current certificates are moved aside on the host (kept as a backup) and the proxy restarts: every HTTPS domain of ${host.name} requests a new certificate${data.staging ? "" : " that browsers do not trust"}. Sites may show a certificate warning for a minute.`}
        confirmLabel="Switch"
        pendingLabel="Switching…"
        isPending={setCa.isPending}
        onConfirm={switchCa}
      />
      <ConfirmDialog
        open={applying}
        onOpenChange={(next) => !next && !apply.isPending && setApplying(false)}
        title="Apply the proxy"
        description={`Starts an apply run of the proxy on ${host.name}: TimeOps writes its files again and (re)creates the Traefik container. Every domain of ${host.name} is down while it restarts; certificates kept on the host are reused, missing ones are requested again.`}
        confirmLabel="Apply"
        pendingLabel="Starting…"
        isPending={apply.isPending}
        onConfirm={applyProxy}
      />
    </Dialog>
  )
}
