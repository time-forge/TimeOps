import { useState } from "react"

import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { Button } from "@/components/ui/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import {
  InputGroup,
  InputGroupAddon,
  InputGroupInput,
  InputGroupText,
} from "@/components/ui/input-group"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  convertMemory,
  CPU_INPUT,
  CPUSET_INPUT,
  DEFAULT_CPU_SHARES,
  limitsSummary,
  MEMORY_INPUT,
  MEMORY_UNITS,
  SHARES_INPUT,
  SWAP_MODES,
  type LimitsForm,
  type MemoryUnit,
  parseLimits,
  type SwapMode,
  WHOLE_MB_INPUT,
} from "@/lib/docker-limits"
import { cn } from "@/lib/utils"

const UNIT_ITEMS = MEMORY_UNITS.map((u) => ({ value: u, label: u }))

/**
 * Memory and CPU limits of a template app (collapsible "Resource limits"; empty = no limit), with an **Advanced** group
 * (memory reservation, swap, CPU shares, CPU set; empty = Docker's default). The parent keeps the values (`LimitsForm`)
 * and turns them into Api limits with `parseLimits`; `problems` are shown under the fields.
 */
export function ResourceLimitsFields({
  value,
  onChange,
  problems,
  disabled,
  defaultOpen,
  defaultAdvancedOpen,
}: {
  value: LimitsForm
  onChange: (next: LimitsForm) => void
  /** By field: `memory`, `cpu` (from `parseLimits` or the Api's `limits.*` details). */
  problems?: Record<string, string>
  disabled?: boolean
  /** Open at first (e.g. when limits are set). */
  defaultOpen?: boolean
  /** Advanced open at first (e.g. when an advanced limit is set). */
  defaultAdvancedOpen?: boolean
}) {
  const [open, setOpen] = useState(defaultOpen ?? false)
  const [advancedOpen, setAdvancedOpen] = useState(defaultAdvancedOpen ?? false)
  const advancedInvalid = ["reservation", "swap", "shares", "cpuset"].some((f) => problems?.[f])
  const set = (patch: Partial<LimitsForm>) => onChange({ ...value, ...patch })
  const parsed = parseLimits(value)
  const summary = (parsed.limits && limitsSummary(parsed.limits)) ?? "No limits"

  return (
    <Collapsible open={open} onOpenChange={setOpen} className="space-y-4 border-t pt-3">
      <CollapsibleTrigger
        render={
          <Button
            type="button"
            variant="ghost"
            className="h-auto w-full justify-start gap-2 px-2 py-1.5 text-left"
          />
        }
      >
        <Icon name="next" className={cn("size-4 transition-transform", open && "rotate-90")} />
        <span className="text-sm font-medium">Resource limits</span>
        <span className="min-w-0 truncate text-xs font-normal text-muted-foreground">
          {summary}
        </span>
      </CollapsibleTrigger>
      <CollapsibleContent className="grid gap-4 sm:grid-cols-2">
        <Field data-invalid={Boolean(problems?.memory)}>
          <FieldLabel htmlFor="docker-limit-memory">Memory limit</FieldLabel>
          <div className="flex gap-2">
            <LimitInput
              id="docker-limit-memory"
              className="flex-1"
              value={value.memory}
              accept={MEMORY_INPUT[value.memoryUnit]}
              placeholder="No limit"
              disabled={disabled}
              invalid={Boolean(problems?.memory)}
              onChange={(memory) => set({ memory })}
              onClear={() => set({ memory: "" })}
            />
            <Select
              items={UNIT_ITEMS}
              value={value.memoryUnit}
              onValueChange={(v) => {
                const unit = (v ?? "MB") as MemoryUnit
                set({
                  memoryUnit: unit,
                  memory: convertMemory(value.memory, value.memoryUnit, unit),
                })
              }}
              disabled={disabled}
            >
              <SelectTrigger className="w-20" aria-label="Memory unit">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {UNIT_ITEMS.map((item) => (
                  <SelectItem key={item.value} value={item.value}>
                    {item.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <FieldDescription className="text-xs">
            A container that needs more is killed (out of memory). PostgreSQL, MySQL and MongoDB
            need at least 256 MB; Redis needs room for its data.
          </FieldDescription>
          {problems?.memory && <FieldError>{problems.memory}</FieldError>}
        </Field>
        <Field data-invalid={Boolean(problems?.cpu)}>
          <FieldLabel htmlFor="docker-limit-cpu">CPU limit</FieldLabel>
          <LimitInput
            id="docker-limit-cpu"
            value={value.cpu}
            accept={CPU_INPUT}
            placeholder="No limit"
            suffix="cores"
            disabled={disabled}
            invalid={Boolean(problems?.cpu)}
            onChange={(cpu) => set({ cpu })}
            onClear={() => set({ cpu: "" })}
          />
          <FieldDescription className="text-xs">
            For example 0.5 or 2. A low limit only slows the container down.
          </FieldDescription>
          {problems?.cpu && <FieldError>{problems.cpu}</FieldError>}
        </Field>

        <Collapsible
          open={advancedOpen || advancedInvalid}
          onOpenChange={setAdvancedOpen}
          className="space-y-4 sm:col-span-2"
        >
          <CollapsibleTrigger
            render={
              <Button
                type="button"
                variant="ghost"
                size="sm"
                className="h-auto justify-start gap-2 px-2 py-1 text-left"
              />
            }
          >
            <Icon
              name="next"
              className={cn(
                "size-4 transition-transform",
                (advancedOpen || advancedInvalid) && "rotate-90"
              )}
            />
            <span className="text-xs font-medium">Advanced</span>
            <span className="text-xs font-normal text-muted-foreground">
              Empty = Docker&apos;s default
            </span>
          </CollapsibleTrigger>
          <CollapsibleContent className="grid gap-4 sm:grid-cols-2">
            <Field data-invalid={Boolean(problems?.reservation)}>
              <FieldLabel htmlFor="docker-limit-reservation">Memory reservation</FieldLabel>
              <LimitInput
                id="docker-limit-reservation"
                value={value.reservation}
                accept={WHOLE_MB_INPUT}
                placeholder="None"
                suffix="MB"
                disabled={disabled}
                invalid={Boolean(problems?.reservation)}
                onChange={(reservation) => set({ reservation })}
                onClear={() => set({ reservation: "" })}
              />
              <FieldDescription className="text-xs">
                A soft limit: when the host runs short of memory, the container is pushed back down
                to this. It is not a guaranteed amount. Not above the memory limit.
              </FieldDescription>
              {problems?.reservation && <FieldError>{problems.reservation}</FieldError>}
            </Field>
            <Field data-invalid={Boolean(problems?.swap)}>
              <FieldLabel htmlFor="docker-limit-swap">Swap</FieldLabel>
              <div className="flex gap-2">
                <Select
                  items={SWAP_MODES}
                  value={value.swapMode}
                  onValueChange={(v) => set({ swapMode: (v ?? "default") as SwapMode })}
                  disabled={disabled}
                >
                  {/* Full width, except "Up to": then the amount takes the rest of the row. */}
                  <SelectTrigger
                    className={value.swapMode === "amount" ? "w-40" : "w-full"}
                    aria-label="Swap"
                  >
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    {SWAP_MODES.map((item) => (
                      <SelectItem key={item.value} value={item.value}>
                        {item.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
                {value.swapMode === "amount" && (
                  <LimitInput
                    id="docker-limit-swap"
                    className="flex-1"
                    value={value.swap}
                    accept={WHOLE_MB_INPUT}
                    placeholder="Amount"
                    suffix="MB"
                    disabled={disabled}
                    invalid={Boolean(problems?.swap)}
                    onChange={(swap) => set({ swap })}
                    onClear={() => set({ swap: "" })}
                  />
                )}
              </div>
              <FieldDescription className="text-xs">
                Disk used as extra memory, on top of the memory limit (needs one). Slow; only where
                the host has swap.
              </FieldDescription>
              {problems?.swap && <FieldError>{problems.swap}</FieldError>}
            </Field>
            <Field data-invalid={Boolean(problems?.shares)}>
              <FieldLabel htmlFor="docker-limit-shares">CPU shares</FieldLabel>
              <LimitInput
                id="docker-limit-shares"
                value={value.shares}
                accept={SHARES_INPUT}
                placeholder={String(DEFAULT_CPU_SHARES)}
                disabled={disabled}
                invalid={Boolean(problems?.shares)}
                onChange={(shares) => set({ shares })}
                onClear={() => set({ shares: "" })}
              />
              <FieldDescription className="text-xs">
                Priority when the CPU is fully busy, relative to other containers (default{" "}
                {DEFAULT_CPU_SHARES}): 512 gets half as much, 2048 twice as much.
              </FieldDescription>
              {problems?.shares && <FieldError>{problems.shares}</FieldError>}
            </Field>
            <Field data-invalid={Boolean(problems?.cpuset)}>
              <FieldLabel htmlFor="docker-limit-cpuset">CPU set</FieldLabel>
              <LimitInput
                id="docker-limit-cpuset"
                value={value.cpuset}
                accept={CPUSET_INPUT}
                placeholder="Any core"
                disabled={disabled}
                invalid={Boolean(problems?.cpuset)}
                onChange={(cpuset) => set({ cpuset })}
                onClear={() => set({ cpuset: "" })}
              />
              <FieldDescription className="text-xs">
                Cores the container may run on, e.g. 0-1 or 0,2. A core the host does not have makes
                the apply fail.
              </FieldDescription>
              {problems?.cpuset && <FieldError>{problems.cpuset}</FieldError>}
            </Field>
          </CollapsibleContent>
        </Collapsible>
      </CollapsibleContent>
    </Collapsible>
  )
}

/**
 * A field taking only what `accept` matches: other keystrokes are ignored (no letters); an optional suffix and a clear
 * button when it has a value. Always the control height; `className` only for its width (e.g. `flex-1` in a row).
 */
function LimitInput({
  id,
  className,
  value,
  accept,
  placeholder,
  suffix,
  disabled,
  invalid,
  onChange,
  onClear,
}: {
  id: string
  className?: string
  value: string
  accept: RegExp
  placeholder: string
  suffix?: string
  disabled?: boolean
  invalid: boolean
  onChange: (value: string) => void
  onClear: () => void
}) {
  return (
    <InputGroup className={className}>
      <InputGroupInput
        id={id}
        inputMode="decimal"
        value={value}
        placeholder={placeholder}
        disabled={disabled}
        aria-invalid={invalid}
        onChange={(e) => {
          if (accept.test(e.target.value)) onChange(e.target.value)
        }}
      />
      {(suffix || value) && (
        <InputGroupAddon align="inline-end">
          {suffix && <InputGroupText>{suffix}</InputGroupText>}
          {value && (
            <IconButton
              icon="close"
              label="Clear"
              size="xs"
              disabled={disabled}
              onClick={onClear}
            />
          )}
        </InputGroupAddon>
      )}
    </InputGroup>
  )
}
