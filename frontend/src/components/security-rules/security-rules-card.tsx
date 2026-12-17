import { useState } from "react"
import { Link } from "@tanstack/react-router"
import { toast } from "sonner"

import type { SecurityRule, SecurityRuleKind } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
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
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { Switch } from "@/components/ui/switch"
import {
  useDeleteSecurityRule,
  useGetSecurityRuleList,
  useUpdateSecurityRule,
} from "@/hooks/api/use-security-rule"
import {
  RULE_KINDS,
  RULE_LIMITS,
  SYSTEM_RULE_OFF_WARNING,
  describeGroups,
  describeLimit,
  toUpdateRequest,
} from "@/lib/security-rule"

/** Settings → Security, above the cards: nothing in them applies. */
export function SecurityRulesIgnoredBanner() {
  const { data } = useGetSecurityRuleList()
  if (!data || data.rulesEnabled) return null
  return (
    <ErrorBanner
      tone="warning"
      title="Security rules are ignored"
      message="TimeOps was started with Security:RulesEnabled=false. Only the system rules apply, with their default numbers. Remove the setting and restart to use the rules below."
    />
  )
}

/** Settings → Security: the rules of one kind, system rules first. System admins only. */
export function SecurityRulesCard({ kind }: { kind: SecurityRuleKind }) {
  const texts = RULE_KINDS[kind]
  const { data, isLoading, error } = useGetSecurityRuleList()
  const update = useUpdateSecurityRule()
  const remove = useDeleteSecurityRule()
  const [search, setSearch] = useState("")
  const [switchingOff, setSwitchingOff] = useState<SecurityRule | null>(null)
  const [deleting, setDeleting] = useState<SecurityRule | null>(null)

  const rules = data?.items.filter((rule) => rule.kind === kind) ?? []
  const created = rules.filter((rule) => !rule.isSystem).length
  const term = search.trim().toLowerCase()
  const visible = rules.filter((rule) => rule.name.toLowerCase().includes(term))

  const setEnabled = (rule: SecurityRule, enabled: boolean) =>
    update.mutate(
      { ruleId: rule.id, request: { ...toUpdateRequest(rule), enabled } },
      {
        onSuccess: () => toast.success(`${rule.name} is ${enabled ? "on" : "off"}`),
        onSettled: () => setSwitchingOff(null),
      }
    )

  return (
    <>
      <Card>
        <CardHeader className="border-b">
          <CardTitle className="flex items-center gap-2">
            {texts.title}
            {data && (
              <span className="text-xs font-normal text-muted-foreground">
                {created}/{RULE_LIMITS.rules} rules
              </span>
            )}
          </CardTitle>
          <CardDescription>{texts.description}</CardDescription>
          <CardAction>
            <Button
              disabled={created >= RULE_LIMITS.rules}
              render={<Link to="/settings/security-rules/new" search={{ kind }} />}
            >
              <Icon name="add" data-icon="inline-start" />
              Create rule
            </Button>
          </CardAction>
        </CardHeader>
        <CardContent className="flex flex-col gap-2">
          {data ? (
            <>
              {rules.length > 0 && (
                <InputGroup className="max-w-sm">
                  <InputGroupAddon>
                    <Icon name="search" />
                  </InputGroupAddon>
                  <InputGroupInput
                    aria-label={`Search ${texts.title.toLowerCase()}`}
                    placeholder="Search by rule name"
                    value={search}
                    onChange={(event) => setSearch(event.target.value)}
                  />
                </InputGroup>
              )}
              {visible.length > 0 ? (
                <ul className="divide-y">
                  {visible.map((rule) => (
                    <RuleRow
                      key={rule.id}
                      rule={rule}
                      pending={update.isPending && update.variables.ruleId === rule.id}
                      onEnabledChange={(enabled) =>
                        rule.isSystem && !enabled
                          ? setSwitchingOff(rule)
                          : setEnabled(rule, enabled)
                      }
                      onDelete={() => setDeleting(rule)}
                    />
                  ))}
                </ul>
              ) : (
                rules.length > 0 && (
                  <p className="py-4 text-sm text-muted-foreground">No rule has this name.</p>
                )
              )}
              {created === 0 && !term && (
                <p className="text-xs text-muted-foreground">
                  You have not created a rule yet. Start with Log only to see whom it would stop.
                </p>
              )}
            </>
          ) : (
            <QueryState isLoading={isLoading} error={error} rows={2} />
          )}
        </CardContent>
      </Card>

      {switchingOff && (
        <ConfirmDialog
          open
          onOpenChange={(open) => !open && setSwitchingOff(null)}
          destructive
          title={`Switch off ${switchingOff.name}`}
          description={SYSTEM_RULE_OFF_WARNING}
          confirmLabel="Switch off"
          isPending={update.isPending}
          onConfirm={() => setEnabled(switchingOff, false)}
        />
      )}
      {deleting && (
        <ConfirmDialog
          open
          onOpenChange={(open) => !open && setDeleting(null)}
          destructive
          title={`Delete ${deleting.name}`}
          description={texts.deleteDescription}
          confirmLabel="Delete rule"
          confirmText={deleting.name}
          isPending={remove.isPending}
          onConfirm={() =>
            remove.mutate(deleting.id, {
              onSuccess: () => toast.success(`Rule ${deleting.name} deleted`),
              onSettled: () => setDeleting(null),
            })
          }
        />
      )}
    </>
  )
}

function RuleRow({
  rule,
  pending,
  onEnabledChange,
  onDelete,
}: {
  rule: SecurityRule
  pending: boolean
  onEnabledChange: (enabled: boolean) => void
  onDelete: () => void
}) {
  const conditions = describeGroups(rule.conditions).join(", or ")
  return (
    <li className="flex items-center gap-4 py-3">
      <div className="min-w-0 flex-1 space-y-1">
        <div className="flex flex-wrap items-center gap-1.5">
          <Link
            to="/settings/security-rules/$ruleId"
            params={{ ruleId: rule.id }}
            className="font-semibold hover:underline"
          >
            {rule.name}
          </Link>
          {rule.isSystem && <ToneBadge tone="muted">System</ToneBadge>}
          {rule.enabled ? (
            <ToneBadge tone={rule.action === "block" ? "success" : "info"}>
              {rule.action === "block" ? "Block" : "Log only"}
            </ToneBadge>
          ) : (
            <ToneBadge tone="warning">Off</ToneBadge>
          )}
        </div>
        <p className="truncate text-xs text-subtle-foreground" title={conditions}>
          {rule.rateLimit && `${describeLimit(rule.rateLimit)} · `}
          {conditions || "Its conditions cannot be read: edit the rule"}
        </p>
      </div>
      <Switch
        aria-label={`${rule.name} active`}
        checked={rule.enabled}
        // Without readable conditions the Api refuses every change: edit or delete the rule.
        disabled={pending || rule.conditions.length === 0}
        onCheckedChange={onEnabledChange}
      />
      <DropdownMenu>
        <DropdownMenuTrigger
          render={<Button variant="ghost" size="icon-sm" aria-label={`Actions for ${rule.name}`} />}
        >
          <Icon name="more" />
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          <DropdownMenuItem
            render={<Link to="/settings/security-rules/$ruleId" params={{ ruleId: rule.id }} />}
          >
            <Icon name="edit" />
            Edit
          </DropdownMenuItem>
          {!rule.isSystem && (
            <DropdownMenuItem variant="destructive" onClick={onDelete}>
              <Icon name="delete" />
              Delete
            </DropdownMenuItem>
          )}
        </DropdownMenuContent>
      </DropdownMenu>
    </li>
  )
}
