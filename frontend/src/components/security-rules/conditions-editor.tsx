import { Fragment } from "react"

import type { SecurityRuleField, SecurityRuleKind } from "@/@types/models"
import { IconButton } from "@/components/shared/icon-button"
import { Button } from "@/components/ui/button"
import { FieldError } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { newCondition, type ConditionDraft } from "@/lib/security-rule-draft"
import {
  HTTP_METHODS,
  OPERATOR_LABELS,
  RULE_KINDS,
  RULE_LIMITS,
  joinValues,
  ruleField,
  splitValues,
  takesOneValue,
  valueHint,
} from "@/lib/security-rule"
import { cn } from "@/lib/utils"

const METHOD_ITEMS = HTTP_METHODS.map((method) => ({ value: method, label: method }))

/** Groups of conditions: "and" inside a group, "or" between groups. */
export function ConditionsEditor({
  kind,
  clientIp,
  groups,
  onChange,
  errorOf,
}: {
  kind: SecurityRuleKind
  /** The user's own address as TimeOps sees it, to compare with what they type. */
  clientIp?: string | null
  groups: ConditionDraft[][]
  onChange: (groups: ConditionDraft[][]) => void
  errorOf: (group: number, condition: number) => string | undefined
}) {
  const removable = groups.length > 1 || groups[0].length > 1
  const edit = (g: number, c: number, change: Partial<ConditionDraft>) =>
    onChange(
      groups.map((group, i) =>
        i === g ? group.map((row, j) => (j === c ? { ...row, ...change } : row)) : group
      )
    )
  const remove = (g: number, c: number) =>
    onChange(
      groups
        .map((group, i) => (i === g ? group.filter((_, j) => j !== c) : group))
        .filter((group) => group.length > 0)
    )
  const and = (g: number) =>
    onChange(groups.map((group, i) => (i === g ? [...group, newCondition(kind)] : group)))

  return (
    <div className="space-y-3">
      {groups.map((group, g) => (
        <Fragment key={group[0].key}>
          {g > 0 && <p className="text-xs font-medium text-muted-foreground">Or</p>}
          <div className="space-y-2 rounded-lg border p-3">
            {group.map((condition, c) => (
              <ConditionRow
                key={condition.key}
                kind={kind}
                clientIp={clientIp}
                condition={condition}
                withLabels={c === 0}
                error={errorOf(g, c)}
                onChange={(change) => edit(g, c, change)}
                onRemove={removable ? () => remove(g, c) : undefined}
              />
            ))}
            <Button
              type="button"
              variant="outline"
              size="sm"
              disabled={group.length >= RULE_LIMITS.conditionsPerGroup}
              onClick={() => and(g)}
            >
              And
            </Button>
          </div>
        </Fragment>
      ))}
      <Button
        type="button"
        variant="outline"
        size="sm"
        disabled={groups.length >= RULE_LIMITS.groups}
        onClick={() => onChange([...groups, [newCondition(kind)]])}
      >
        Or
      </Button>
    </div>
  )
}

/** A label over the first row of a group; the controls name themselves for screen readers. */
function Cell({
  label,
  className,
  children,
}: {
  label: string | false
  className?: string
  children: React.ReactNode
}) {
  return (
    <div className={cn("space-y-1.5", className)}>
      {label !== false && (
        <p aria-hidden className="text-sm font-medium">
          {label || "\u00a0"}
        </p>
      )}
      {children}
    </div>
  )
}

function ConditionRow({
  kind,
  clientIp,
  condition,
  withLabels,
  error,
  onChange,
  onRemove,
}: {
  kind: SecurityRuleKind
  clientIp?: string | null
  condition: ConditionDraft
  withLabels: boolean
  error?: string
  onChange: (change: Partial<ConditionDraft>) => void
  onRemove?: () => void
}) {
  const field = ruleField(condition.field)
  // A rate limit saved before may still have a Client IP: shown by its name, until another field is picked.
  const fields = [...new Set([...RULE_KINDS[kind].fields, condition.field])].map((value) => ({
    value,
    label: ruleField(value).label,
  }))
  const operators = field.operators.map((value) => ({ value, label: OPERATOR_LABELS[value] }))
  const hint = valueHint(condition.field, condition.operator)
  return (
    <div className="flex flex-wrap items-start gap-2 sm:flex-nowrap">
      <Cell label={withLabels && "Field"}>
        <Select
          items={fields}
          value={condition.field}
          onValueChange={(value: SecurityRuleField | null) =>
            value &&
            value !== condition.field &&
            // The old operator and values mean nothing for another field.
            onChange({ field: value, operator: ruleField(value).operators[0], text: "" })
          }
        >
          <SelectTrigger className="w-32" aria-label="Field">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {fields.map((item) => (
              <SelectItem key={item.value} value={item.value}>
                {item.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </Cell>
      <Cell label={withLabels && "Operator"}>
        <Select
          items={operators}
          value={condition.operator}
          onValueChange={(value) =>
            value &&
            onChange({
              operator: value,
              text: takesOneValue(value) ? (splitValues(condition.text)[0] ?? "") : condition.text,
            })
          }
        >
          <SelectTrigger className="w-44" aria-label="Operator">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {operators.map((item) => (
              <SelectItem key={item.value} value={item.value}>
                {item.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </Cell>
      <Cell label={withLabels && "Value"} className="min-w-40 flex-1">
        {condition.field === "method" ? (
          <Select
            // Base UI keeps the mode it started with.
            key={takesOneValue(condition.operator) ? "one" : "several"}
            multiple={!takesOneValue(condition.operator)}
            items={METHOD_ITEMS}
            value={
              takesOneValue(condition.operator)
                ? condition.text || null
                : splitValues(condition.text)
            }
            onValueChange={(value: string | string[] | null) =>
              onChange({ text: Array.isArray(value) ? joinValues(value) : (value ?? "") })
            }
          >
            <SelectTrigger className="w-full" aria-label="Value" aria-invalid={Boolean(error)}>
              <SelectValue placeholder="Select…" />
            </SelectTrigger>
            <SelectContent>
              {METHOD_ITEMS.map((item) => (
                <SelectItem key={item.value} value={item.value}>
                  {item.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        ) : (
          <Input
            aria-label="Value"
            className="font-mono"
            autoComplete="off"
            spellCheck={false}
            aria-invalid={Boolean(error)}
            value={condition.text}
            onChange={(event) => onChange({ text: event.target.value })}
          />
        )}
        {error ? (
          <FieldError>{error}</FieldError>
        ) : (
          hint && <p className="text-xs text-muted-foreground">{hint}</p>
        )}
        {condition.field === "client_ip" && clientIp && (
          <p className="text-xs text-muted-foreground">
            Your address now: <span className="font-mono text-foreground">{clientIp}</span>
          </p>
        )}
      </Cell>
      {onRemove && (
        <Cell label={withLabels && ""}>
          <IconButton icon="close" label="Remove condition" onClick={onRemove} />
        </Cell>
      )}
    </div>
  )
}
