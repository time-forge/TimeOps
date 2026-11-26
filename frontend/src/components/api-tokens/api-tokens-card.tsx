import { useState } from "react"
import { toast } from "sonner"

import type { ApiToken, CreatedApiToken } from "@/@types/models"
import { CreateApiTokenDialog } from "@/components/api-tokens/create-api-token-dialog"
import { CreatedApiTokenDialog } from "@/components/api-tokens/created-api-token-dialog"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { EmptyState, QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Card,
  CardAction,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { useGetAllApiTokens, useGetMyApiTokens, useRevokeApiToken } from "@/hooks/api/use-api-token"
import { useGetMe } from "@/hooks/api/use-auth"
import { API_TOKEN_STATUS_TONE, SYSTEM_ADMIN_ROLE } from "@/lib/api-token"
import { formatAgo } from "@/lib/format"

type View = "mine" | "all"

const formatDate = (iso: string) => new Date(iso).toLocaleDateString()

function TokenTable({
  tokens,
  showOwner,
  onRevoke,
}: {
  tokens: ApiToken[]
  showOwner: boolean
  onRevoke: (t: ApiToken) => void
}) {
  if (tokens.length === 0)
    return (
      <EmptyState
        title="No access tokens yet"
        description="Create one to connect Claude or another MCP client to TimeOps."
      />
    )
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Name</TableHead>
          {showOwner && <TableHead>Owner</TableHead>}
          <TableHead>Scopes</TableHead>
          <TableHead>Workspaces</TableHead>
          <TableHead>Expires</TableHead>
          <TableHead>Last used</TableHead>
          <TableHead>Status</TableHead>
          <TableHead className="w-10" />
        </TableRow>
      </TableHeader>
      <TableBody>
        {tokens.map((t) => (
          <TableRow key={t.id}>
            <TableCell>
              <div className="font-medium">{t.name}</div>
              <div className="font-mono text-xs text-muted-foreground">{t.displayPrefix}…</div>
            </TableCell>
            {showOwner && <TableCell className="text-sm">{t.ownerEmail ?? "—"}</TableCell>}
            <TableCell>
              <div className="flex flex-wrap gap-1">
                {t.scopes.map((s) => (
                  <ToneBadge key={s} tone="info">
                    {s}
                  </ToneBadge>
                ))}
              </div>
            </TableCell>
            <TableCell className="text-sm">
              {t.allWorkspaces ? "All" : t.workspaces.map((w) => w.name).join(", ") || "—"}
            </TableCell>
            <TableCell className="text-sm">{formatDate(t.expiresAt)}</TableCell>
            <TableCell className="text-sm text-muted-foreground">
              {t.lastUsedAt ? formatAgo(t.lastUsedAt) : "Never"}
            </TableCell>
            <TableCell>
              <ToneBadge tone={API_TOKEN_STATUS_TONE[t.status]}>{t.status}</ToneBadge>
            </TableCell>
            <TableCell>
              {t.status !== "revoked" && (
                <IconButton
                  icon="delete"
                  label={`Revoke ${t.name}`}
                  tone="danger"
                  size="sm"
                  onClick={() => onRevoke(t)}
                />
              )}
            </TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  )
}

/** Settings → Access tokens: the user's personal access tokens for MCP; system admins also see everyone's. */
export function ApiTokensCard() {
  const me = useGetMe()
  const isAdmin = me.data?.roles.includes(SYSTEM_ADMIN_ROLE) ?? false
  const [view, setView] = useState<View>("mine")
  const mine = useGetMyApiTokens()
  const all = useGetAllApiTokens(isAdmin && view === "all")
  const revoke = useRevokeApiToken()
  const [creating, setCreating] = useState(false)
  const [created, setCreated] = useState<CreatedApiToken | null>(null)
  const [revoking, setRevoking] = useState<ApiToken | null>(null)
  const query = view === "all" ? all : mine

  const confirmRevoke = () => {
    if (!revoking) return
    revoke.mutate(
      { tokenId: revoking.id, any: view === "all" },
      {
        onSuccess: () => {
          toast.success(`Access token ${revoking.name} revoked`)
          setRevoking(null)
        },
      }
    )
  }

  return (
    <Card className="max-w-5xl">
      <CardHeader>
        <CardTitle>Access tokens</CardTitle>
        <CardDescription>
          Personal access tokens let MCP clients (Claude Code, claude.ai connectors) use TimeOps as
          you. Each token is limited to its workspaces and scopes and expires on its own.
        </CardDescription>
        <CardAction>
          <Button size="sm" onClick={() => setCreating(true)}>
            <Icon name="add" data-icon="inline-start" />
            New token
          </Button>
        </CardAction>
      </CardHeader>
      <CardContent className="flex flex-col gap-3">
        {isAdmin && (
          <Tabs value={view} onValueChange={(v) => setView(v as View)}>
            <TabsList>
              <TabsTrigger value="mine">My tokens</TabsTrigger>
              <TabsTrigger value="all">All users</TabsTrigger>
            </TabsList>
          </Tabs>
        )}
        <QueryState isLoading={query.isLoading} error={query.error} rows={2} />
        {query.data && (
          <TokenTable tokens={query.data} showOwner={view === "all"} onRevoke={setRevoking} />
        )}
      </CardContent>

      <CreateApiTokenDialog open={creating} onOpenChange={setCreating} onCreated={setCreated} />
      <CreatedApiTokenDialog created={created} onClose={() => setCreated(null)} />
      <ConfirmDialog
        open={revoking !== null}
        onOpenChange={(open) => !open && setRevoking(null)}
        onConfirm={confirmRevoke}
        title={`Revoke ${revoking?.name ?? ""}?`}
        description="Clients using this token stop working at once. This cannot be undone."
        confirmLabel="Revoke"
        pendingLabel="Revoking…"
        isPending={revoke.isPending}
        destructive
      />
    </Card>
  )
}
