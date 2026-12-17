import { zodResolver } from "@hookform/resolvers/zod"
import { isAxiosError } from "axios"
import { useState } from "react"
import { useNavigate } from "@tanstack/react-router"
import { Controller, useForm, useWatch, type Path } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { ApiErrorResponse } from "@/@types/common"
import type { SecurityRule, SecurityRuleKind } from "@/@types/models"
import { ConditionsEditor } from "@/components/security-rules/conditions-editor"
import { SecurityRulePage } from "@/components/security-rules/security-rule-page"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import {
  Field,
  FieldContent,
  FieldDescription,
  FieldError,
  FieldLabel,
  FieldSet,
  FieldTitle,
} from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { RadioGroup, RadioGroupItem } from "@/components/ui/radio-group"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { ToneBadge } from "@/components/shared/status"
import { Spinner } from "@/components/ui/spinner"
import {
  useCreateSecurityRule,
  useGetSecurityRuleList,
  useUpdateSecurityRule,
} from "@/hooks/api/use-security-rule"
import { applyApiErrors } from "@/lib/form-errors"
import { fromDrafts, toDrafts, type ConditionDraft } from "@/lib/security-rule-draft"
import {
  PERIOD_UNITS,
  RULE_KINDS,
  RULE_LIMITS,
  SYSTEM_RULE_OFF_WARNING,
  countsUiRequests,
  describeGroups,
  namesWhoMayComeIn,
  splitPeriod,
  splitValues,
  takesOneValue,
} from "@/lib/security-rule"

const requestsMessage = `${RULE_LIMITS.minRequests} to ${RULE_LIMITS.maxRequests.toLocaleString("en-US")} requests.`
const periodMessage = "10 seconds to 1 hour."
const schema = z
  .object({
    name: z.string().trim().min(1, "Enter a name.").max(RULE_LIMITS.name),
    groups: z.array(
      z.array(
        z
          .custom<ConditionDraft>()
          .refine((c) => splitValues(c.text).length > 0, {
            path: ["text"],
            message: "Enter a value.",
          })
          .refine((c) => !takesOneValue(c.operator) || splitValues(c.text).length <= 1, {
            path: ["text"],
            message: "One value only. For several values, use is in or is not in.",
          })
      )
    ),
    permitLimit: z
      .number({ error: requestsMessage })
      .int(requestsMessage)
      .min(RULE_LIMITS.minRequests, requestsMessage)
      .max(RULE_LIMITS.maxRequests, requestsMessage),
    periodCount: z.number({ error: periodMessage }).int("A whole number."),
    periodUnit: z.number(),
    action: z.enum(["log", "block"]),
    enabled: z.boolean(),
  })
  .refine(
    ({ periodCount, periodUnit }) => {
      const seconds = periodCount * periodUnit
      return seconds >= RULE_LIMITS.minPeriodSeconds && seconds <= RULE_LIMITS.maxPeriodSeconds
    },
    { path: ["periodCount"], message: periodMessage }
  )
type RuleForm = z.infer<typeof schema>
const FIELDS = ["name", "action"] as const
const codeFields = { SECURITY_RULE_NAME_TAKEN: "name" } as const

const UNIT_ITEMS = PERIOD_UNITS.map(({ seconds, label }) => ({
  value: String(seconds),
  label: `${label}s`,
}))
const DEFAULT_REQUESTS = 60
const DEFAULT_WINDOW_SECONDS = 60
const CONDITION_FIELD = /^conditions\[(\d+)\]\[(\d+)\]/

/**
 * The Api names a value (`conditions[0][1].values[2]`); the form shows the problem under its condition. A system rule
 * has no condition inputs: its problems stay unmapped and go to the box.
 */
const fieldMap = (error: unknown, isSystem: boolean): Record<string, Path<RuleForm>> => {
  const map: Record<string, Path<RuleForm>> = {
    "rateLimit.permitLimit": "permitLimit",
    "rateLimit.windowSeconds": "periodCount",
  }
  if (isSystem) return map
  const details = isAxiosError<ApiErrorResponse>(error)
    ? error.response?.data?.error?.details
    : undefined
  for (const field of Object.keys(details ?? {})) {
    const [, group, condition] = CONDITION_FIELD.exec(field) ?? []
    if (group && condition) map[field] = `groups.${Number(group)}.${Number(condition)}.text`
    else if (field === "conditions") map[field] = "groups.0.0.text"
  }
  return map
}

const FORM_ID = "security-rule-form"

/** Save sits in the header, so the first wrong input may be out of sight: bring it into view once it is marked. */
const showFirstError = () =>
  requestAnimationFrame(() =>
    document.querySelector(`#${FORM_ID} [aria-invalid="true"]`)?.scrollIntoView({ block: "center" })
  )

/** The page to create a rule of a kind, or change one (`rule`). A system rule keeps its conditions. Saving applies it at once. */
export function SecurityRuleForm({
  kind,
  rule: current,
}: {
  kind: SecurityRuleKind
  rule?: SecurityRule
}) {
  // The rule as the form shows it: a later refetch must not bring a newer change token, or Save would
  // overwrite someone else's change without a conflict.
  const [rule] = useState(current)
  const texts = RULE_KINDS[kind]
  const isRateLimit = kind === "rate_limit"
  const clientIp = useGetSecurityRuleList().data?.clientIp
  const navigate = useNavigate()
  const create = useCreateSecurityRule({ meta: { skipErrorToast: true } })
  const update = useUpdateSecurityRule({ meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const [confirming, setConfirming] = useState<RuleForm | null>(null)
  const period = splitPeriod(rule?.rateLimit?.windowSeconds ?? DEFAULT_WINDOW_SECONDS)
  const form = useForm<RuleForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: rule?.name ?? "",
      groups: toDrafts(kind, rule?.conditions ?? []),
      permitLimit: rule?.rateLimit?.permitLimit ?? DEFAULT_REQUESTS,
      periodCount: period.count,
      periodUnit: period.unit.seconds,
      action: rule?.action ?? "log",
      enabled: rule?.enabled ?? true,
    },
  })
  const { errors } = form.formState
  const [drafts, action, enabled] = useWatch({
    control: form.control,
    name: ["groups", "action", "enabled"],
  })
  const conditions = fromDrafts(drafts)
  const pending = create.isPending || update.isPending
  const leave = () => void navigate({ to: "/settings", search: { tab: "security" } })

  const save = (values: RuleForm) => {
    setApiError(null)
    const request = {
      name: values.name,
      action: values.action,
      enabled: values.enabled,
      conditions: rule?.isSystem ? rule.conditions : fromDrafts(values.groups),
      rateLimit: isRateLimit
        ? {
            permitLimit: values.permitLimit,
            windowSeconds: values.periodCount * values.periodUnit,
          }
        : null,
    }
    const callbacks = {
      onSuccess: (saved: SecurityRule) => {
        toast.success(`Rule ${saved.name} ${rule ? "saved" : "created"}`)
        leave()
      },
      onError: (error: unknown) => {
        setConfirming(null)
        setApiError(
          applyApiErrors(error, FIELDS, form.setError, {
            codeFields,
            fieldMap: fieldMap(error, rule?.isSystem ?? false),
          })
        )
        showFirstError()
      },
    }
    if (rule)
      update.mutate(
        { ruleId: rule.id, request: { ...request, changeToken: rule.changeToken } },
        callbacks
      )
    else create.mutate({ ...request, kind }, callbacks)
  }

  const onSubmit = form.handleSubmit((values) => {
    const protectedNow = rule?.isSystem && rule.enabled && rule.action === "block"
    if (protectedNow && (!values.enabled || values.action === "log")) setConfirming(values)
    else save(values)
  }, showFirstError)

  return (
    <SecurityRulePage
      title={rule?.name ?? texts.newTitle}
      meta={rule?.isSystem && <ToneBadge tone="muted">System</ToneBadge>}
      description={
        rule?.isSystem
          ? "Brought by TimeOps: it can change or be switched off, but not deleted. A saved change applies at once."
          : rule
            ? "A saved change applies at once."
            : texts.formDescription
      }
      error={apiError}
      actions={
        <>
          <Button type="button" variant="outline" disabled={pending} onClick={leave}>
            Cancel
          </Button>
          <Button type="submit" form={FORM_ID} disabled={pending}>
            {pending && <Spinner data-icon="inline-start" />}
            {rule ? "Save" : "Create rule"}
          </Button>
        </>
      }
    >
      <form id={FORM_ID} onSubmit={(event) => void onSubmit(event)} noValidate>
        <FieldSet disabled={pending} className="gap-4">
          <Card>
            <CardContent>
              <Field data-invalid={Boolean(errors.name)}>
                <FieldLabel htmlFor="rule-name">Rule name</FieldLabel>
                <Input
                  id="rule-name"
                  autoComplete="off"
                  maxLength={RULE_LIMITS.name}
                  aria-invalid={Boolean(errors.name)}
                  {...form.register("name")}
                />
                <FieldError errors={[errors.name]} />
                <FieldDescription className="text-xs">
                  Give your rule a descriptive name. The log uses it.
                </FieldDescription>
              </Field>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>When incoming requests match…</CardTitle>
              <CardDescription>
                {rule?.isSystem
                  ? "The conditions of a system rule cannot change."
                  : "And: all conditions of a group must match. Or: one of the groups must match."}
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-4">
              {!rule?.isSystem && (
                <Controller
                  control={form.control}
                  name="groups"
                  render={({ field }) => (
                    <ConditionsEditor
                      kind={kind}
                      clientIp={clientIp}
                      groups={field.value}
                      onChange={field.onChange}
                      errorOf={(g, c) => errors.groups?.[g]?.[c]?.text?.message}
                    />
                  )}
                />
              )}
              <div className="space-y-1.5">
                <p className="text-sm font-medium">Preview</p>
                <div className="space-y-1 rounded-lg border bg-muted/40 p-3 font-mono text-xs break-words">
                  {describeGroups(conditions).map((line, i) => (
                    <p key={i}>
                      {i > 0 && <span className="text-muted-foreground">or </span>}
                      {line}
                    </p>
                  ))}
                </div>
              </div>
              {!isRateLimit && namesWhoMayComeIn(conditions) && (
                <p className="text-xs text-subtle-foreground">
                  Everyone whose address you do not name is meant. Put all addresses that may come
                  in into this one rule: two such rules block each other&apos;s addresses.
                </p>
              )}
              {isRateLimit && !rule?.isSystem && countsUiRequests(conditions) && (
                <ErrorBanner
                  tone="warning"
                  title="This rule also counts the pages of TimeOps"
                  message="Opening one page sends many requests. With a low limit the clients it matches can no longer use TimeOps, this page included. Use a high number, and try Log only first."
                />
              )}
            </CardContent>
          </Card>

          {isRateLimit && (
            <Card>
              <CardHeader>
                <CardTitle>When the rate exceeds…</CardTitle>
                <CardDescription>
                  Counted per client IP address. An IPv6 client counts as its /64 network.
                </CardDescription>
              </CardHeader>
              <CardContent>
                <div className="flex flex-wrap items-start gap-3">
                  <Field className="w-40" data-invalid={Boolean(errors.permitLimit)}>
                    <FieldLabel htmlFor="rule-requests">Requests</FieldLabel>
                    <Input
                      id="rule-requests"
                      type="number"
                      min={RULE_LIMITS.minRequests}
                      max={RULE_LIMITS.maxRequests}
                      aria-invalid={Boolean(errors.permitLimit)}
                      {...form.register("permitLimit", { valueAsNumber: true })}
                    />
                    <FieldError errors={[errors.permitLimit]} />
                  </Field>
                  <Field className="w-64" data-invalid={Boolean(errors.periodCount)}>
                    <FieldLabel htmlFor="rule-period">Period</FieldLabel>
                    <div className="flex gap-2">
                      <Input
                        id="rule-period"
                        type="number"
                        min={1}
                        className="flex-1"
                        aria-invalid={Boolean(errors.periodCount)}
                        {...form.register("periodCount", { valueAsNumber: true })}
                      />
                      <Controller
                        control={form.control}
                        name="periodUnit"
                        render={({ field }) => (
                          <Select
                            items={UNIT_ITEMS}
                            value={String(field.value)}
                            onValueChange={(value) => {
                              if (!value) return
                              field.onChange(Number(value))
                              // The error is about number and unit together, but sits on the number.
                              if (form.formState.isSubmitted) void form.trigger("periodCount")
                            }}
                          >
                            <SelectTrigger className="w-32" aria-label="Period unit">
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              {UNIT_ITEMS.map((unit) => (
                                <SelectItem key={unit.value} value={unit.value}>
                                  {unit.label}
                                </SelectItem>
                              ))}
                            </SelectContent>
                          </Select>
                        )}
                      />
                    </div>
                    <FieldError errors={[errors.periodCount]} />
                    <FieldDescription className="text-xs">10 seconds to 1 hour.</FieldDescription>
                  </Field>
                </div>
              </CardContent>
            </Card>
          )}

          <Card>
            <CardHeader>
              <CardTitle>Then take action…</CardTitle>
            </CardHeader>
            <CardContent>
              <RadioGroup
                aria-label="Action"
                className="sm:grid-cols-2"
                value={action}
                onValueChange={(value) => form.setValue("action", value as RuleForm["action"])}
              >
                {texts.actions.map((item) => (
                  <FieldLabel key={item.value} htmlFor={`rule-action-${item.value}`}>
                    <Field orientation="horizontal">
                      <FieldContent>
                        <FieldTitle>{item.label}</FieldTitle>
                        <FieldDescription className="text-xs">{item.description}</FieldDescription>
                      </FieldContent>
                      <RadioGroupItem id={`rule-action-${item.value}`} value={item.value} />
                    </Field>
                  </FieldLabel>
                ))}
              </RadioGroup>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>Status</CardTitle>
              <CardDescription>Whether the rule applies.</CardDescription>
            </CardHeader>
            <CardContent>
              <RadioGroup
                aria-label="Status"
                value={enabled ? "active" : "disabled"}
                onValueChange={(value) => form.setValue("enabled", value === "active")}
              >
                <Field orientation="horizontal">
                  <RadioGroupItem id="rule-disabled" value="disabled" />
                  <FieldLabel htmlFor="rule-disabled">Disabled</FieldLabel>
                </Field>
                <Field orientation="horizontal">
                  <RadioGroupItem id="rule-active" value="active" />
                  <FieldLabel htmlFor="rule-active">Active</FieldLabel>
                </Field>
              </RadioGroup>
            </CardContent>
          </Card>
        </FieldSet>
      </form>
      {confirming && (
        <ConfirmDialog
          open
          onOpenChange={(open) => !open && setConfirming(null)}
          destructive
          title={confirming.enabled ? "Only log sign-in attempts" : "Switch off this system rule"}
          description={SYSTEM_RULE_OFF_WARNING}
          confirmLabel={confirming.enabled ? "Only log" : "Switch off"}
          isPending={pending}
          onConfirm={() => save(confirming)}
        />
      )}
    </SecurityRulePage>
  )
}
