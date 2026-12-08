import { useState } from "react"
import { Link } from "@tanstack/react-router"

import type { DockerConnection } from "@/@types/models"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { useGetSecretList } from "@/hooks/api/use-secret"
import { useGetSecretGroupList } from "@/hooks/api/use-secret-group"
import { useCopy } from "@/hooks/use-copy"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { resolvedSecrets } from "@/lib/secret-group"
import { secretReference } from "@/lib/secret-name"

const MASK = "••••••••"

/** Fills a template's connection URL; `password` is shown as given (masked or real). */
function fillUrl(c: DockerConnection, host: string, port: number, password: string) {
  const values: Record<string, string> = {
    user: encodeURIComponent(c.user ?? ""),
    password,
    host,
    port: String(port),
    database: encodeURIComponent(c.database ?? ""),
  }
  return c.urlTemplate.replace(/\{(\w+)\}/g, (match, key: string) => values[key] ?? match)
}

function CopyValue({ value, label }: { value: string; label: string }) {
  const { copied, copy } = useCopy()
  return (
    <IconButton
      icon={copied ? "copied" : "copy"}
      label={label}
      size="xs"
      onClick={() => copy(value)}
    />
  )
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="grid grid-cols-[7rem_1fr] items-center gap-3 px-4 py-2.5 text-xs">
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="flex min-w-0 items-center gap-1.5">{children}</dd>
    </div>
  )
}

/**
 * How to reach a template app's main service (`DockerAppResponse.connection`): inside the project network and, when
 * published, from outside. The response never holds the password: a stored one is revealed on demand (audited by the
 * Api, kept in this component only). A workspace secret is never revealed (no reveal for workspace secrets): the card
 * names it and its group (a link to Secrets filtered on it) and copies its reference, `${{ secrets.NAME }}`; the URL is
 * copied with that reference as the password, which TimeOps resolves where it is used.
 */
export function DockerConnectionCard({
  connection: c,
  secretGroupIds,
  onReveal,
}: {
  connection: DockerConnection
  /** The app's secret groups, in order: the group holding `c.passwordSecret` is the last one with that name. */
  secretGroupIds: string[]
  /** Reveals `c.passwordInput` (audited). */
  onReveal: (input: string) => Promise<string>
}) {
  const workspaceId = useWorkspaceId()
  const { data: allSecrets } = useGetSecretList(workspaceId)
  const { data: groups } = useGetSecretGroupList(workspaceId)
  const holder = c.passwordSecret
    ? resolvedSecrets(allSecrets ?? [], secretGroupIds).find((s) => s.name === c.passwordSecret)
    : undefined
  const group = holder ? groups?.find((g) => g.id === holder.groupId) : undefined
  const reference = c.passwordSecret ? secretReference(c.passwordSecret) : null
  const { copied: referenceCopied, copy: copyReference } = useCopy()
  const [password, setPassword] = useState<string | null>(null)
  const [showing, setShowing] = useState(false)
  const [loading, setLoading] = useState(false)
  const { copied: urlCopied, copy: copyUrl } = useCopy()
  const { copied: passwordCopied, copy: copyPassword } = useCopy()

  const external = c.externalHost !== null && c.externalPort !== null
  const host = external ? c.externalHost! : c.internalHost
  const port = external ? c.externalPort! : c.internalPort

  const load = async () => {
    if (password !== null) return password
    if (!c.passwordInput) return null
    setLoading(true)
    try {
      const value = await onReveal(c.passwordInput)
      setPassword(value)
      return value
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="overflow-hidden rounded-xl border bg-card">
      <div className="flex h-9 items-center gap-2 border-b px-4 text-xs">
        <span className="font-semibold">Connection</span>
        <span className="font-mono text-muted-foreground">{c.scheme}</span>
        <span className="ml-auto text-muted-foreground">
          {external ? "Published on the host" : "Reachable from containers of this app only"}
        </span>
      </div>
      <dl className="divide-y">
        <Row label="Internal">
          <span className="truncate font-mono">
            {c.internalHost}:{c.internalPort}
          </span>
          <CopyValue
            value={`${c.internalHost}:${c.internalPort}`}
            label="Copy the internal address"
          />
        </Row>
        <Row label="External">
          {external ? (
            <>
              <span className="truncate font-mono">
                {c.externalHost}:{c.externalPort}
              </span>
              <CopyValue
                value={`${c.externalHost}:${c.externalPort}`}
                label="Copy the external address"
              />
            </>
          ) : (
            <span className="text-muted-foreground">
              Not published: set a host port in Configuration and apply.
            </span>
          )}
        </Row>
        {c.database !== null && (
          <Row label="Database">
            <span className="truncate font-mono">{c.database}</span>
            <CopyValue value={c.database} label="Copy the database name" />
          </Row>
        )}
        {c.user !== null && (
          <Row label="User">
            <span className="truncate font-mono">{c.user}</span>
            <CopyValue value={c.user} label="Copy the user" />
          </Row>
        )}
        {(c.passwordInput || c.passwordSecret) && (
          <Row label="Password">
            {c.passwordInput ? (
              <>
                <span className="truncate font-mono">
                  {showing && password !== null ? password : MASK}
                </span>
                <IconButton
                  icon={showing ? "hide" : "show"}
                  label={showing ? "Hide the password" : "Show the password"}
                  size="xs"
                  loading={loading}
                  onClick={() => {
                    if (showing) setShowing(false)
                    else void load().then(() => setShowing(true))
                  }}
                />
                <IconButton
                  icon={passwordCopied ? "copied" : "copy"}
                  label="Copy the password"
                  size="xs"
                  disabled={loading}
                  onClick={() => void load().then((v) => v !== null && copyPassword(v))}
                />
              </>
            ) : (
              <>
                <Icon name="lock" className="size-3.5 shrink-0 text-muted-foreground" />
                <span className="truncate text-subtle-foreground">
                  Workspace secret <span className="font-mono">{c.passwordSecret}</span>
                  {group && <span className="text-muted-foreground"> · group {group.name}</span>}
                </span>
                <IconButton
                  icon={referenceCopied ? "copied" : "copy"}
                  label={`Copy the reference ${reference}`}
                  size="xs"
                  onClick={() => reference && copyReference(reference)}
                />
                <Button
                  variant="ghost"
                  size="xs"
                  render={<Link to="/secrets" search={{ group: holder?.groupId }} />}
                >
                  Secrets
                  <Icon name="next" data-icon="inline-end" />
                </Button>
              </>
            )}
          </Row>
        )}
        <Row label="URL">
          <span className="truncate font-mono text-subtle-foreground">
            {fillUrl(c, host, port, showing && password !== null ? password : MASK)}
          </span>
          <IconButton
            icon={urlCopied ? "copied" : "copy"}
            label={
              c.passwordInput
                ? "Copy the URL with the password"
                : `Copy the URL with ${reference} as the password`
            }
            size="xs"
            disabled={loading}
            onClick={() =>
              void load().then((v) =>
                copyUrl(
                  fillUrl(c, host, port, v !== null ? encodeURIComponent(v) : (reference ?? ""))
                )
              )
            }
          />
        </Row>
      </dl>
      {reference && (
        <p className="border-t px-4 py-2 text-xs text-muted-foreground">
          The URL is copied with <span className="font-mono">{reference}</span> in place of the
          password: paste it into another Docker app&apos;s compose file and TimeOps fills the value
          when it runs. Workspace secret values are never shown.
        </p>
      )}
    </div>
  )
}
