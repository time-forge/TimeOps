// The conditions of a security rule while the form edits them.
import type { SecurityRuleCondition, SecurityRuleKind } from "@/@types/models"
import {
  RULE_KINDS,
  joinValues,
  ruleField,
  splitValues,
  toApiOperator,
  toFormOperator,
  type RuleFormOperator,
} from "@/lib/security-rule"

/** A condition being edited: its values as typed, and a key of its own so a removed row does not move the others' input. */
export type ConditionDraft = {
  key: number
  field: SecurityRuleCondition["field"]
  operator: RuleFormOperator
  text: string
}

let nextKey = 0
export const newCondition = (kind: SecurityRuleKind): ConditionDraft => {
  const field = RULE_KINDS[kind].fields[0]
  return { key: nextKey++, field, operator: ruleField(field).operators[0], text: "" }
}

/** At least one row, also for a rule whose stored conditions cannot be read. */
export const toDrafts = (
  kind: SecurityRuleKind,
  groups: readonly SecurityRuleCondition[][]
): ConditionDraft[][] =>
  groups.length === 0
    ? [[newCondition(kind)]]
    : groups.map((group) =>
        group.map((condition) => ({
          key: nextKey++,
          field: condition.field,
          operator: toFormOperator(condition),
          // The Api keeps a method as it was sent; the select knows upper case only.
          text: joinValues(
            condition.field === "method"
              ? condition.values.map((v) => v.toUpperCase())
              : condition.values
          ),
        }))
      )

export const fromDrafts = (groups: readonly ConditionDraft[][]): SecurityRuleCondition[][] =>
  groups.map((group) =>
    group.map(({ field, operator, text }) => ({
      field,
      operator: toApiOperator(operator),
      values: splitValues(text),
    }))
  )
