import { useState } from "react"

import type { DockerTemplate, WorkspaceSecret } from "@/@types/models"
import { SecretPicker } from "@/components/apps/secret-picker"
import type { SecretGroupBinding } from "@/lib/secret-group"
import { IconButton } from "@/components/shared/icon-button"
import {
  Combobox,
  ComboboxContent,
  ComboboxEmpty,
  ComboboxInput,
  ComboboxItem,
  ComboboxList,
} from "@/components/ui/combobox"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { useCopy } from "@/hooks/use-copy"
import {
  isSecretReference,
  referencedSecret,
  VERSION_INPUT,
  type TemplateValues,
} from "@/lib/docker-template"

/**
 * The form of a Docker template, rendered from its inputs (spec 2026-12-04-docker-templates-design): text, number, select
 * and secret fields; a text with options offers them as suggestions and still takes any value (an image tag). A secret field takes a value (stored encrypted on the app; empty = generated on create, kept on
 * edit) or `${{ secrets.NAME }}` (a workspace secret). The Api checks the same rules; its errors come back per input.
 */
export function TemplateInputsForm({
  template,
  values,
  secrets,
  onValuesChange,
  onSecretsChange,
  problems,
  editing,
  disabled,
  workspaceSecrets,
  secretGroups,
  storedInputs,
  onReveal,
}: {
  template: DockerTemplate
  values: TemplateValues
  secrets: TemplateValues
  onValuesChange: (values: TemplateValues) => void
  onSecretsChange: (secrets: TemplateValues) => void
  /** Api problems by input name. */
  problems?: Record<string, string>
  /** Secret fields: empty keeps the current value (edit) instead of generating one (create). */
  editing: boolean
  disabled?: boolean
  /** Secrets the app's groups resolve, offered by "Insert secret". */
  workspaceSecrets?: WorkspaceSecret[]
  /** The app's secret group, picked in "Insert secret". */
  secretGroups?: SecretGroupBinding
  /** Edit: secret inputs whose value is stored on the app (they can be revealed). */
  storedInputs?: string[]
  /** Edit: the stored value of a secret input (audited by the Api). */
  onReveal?: (input: string) => Promise<string>
}) {
  return (
    <div className="grid gap-4 sm:grid-cols-2">
      {template.inputs.map((input) => {
        const id = `template-input-${input.name}`
        const secret = input.type === "secret"
        const value = secret ? (secrets[input.name] ?? "") : (values[input.name] ?? "")
        const referenced = secret ? referencedSecret(value) : null
        // A reference the app's groups no longer resolve (the group changed): saving would fail.
        const unresolved =
          referenced !== null &&
          workspaceSecrets !== undefined &&
          !workspaceSecrets.some((s) => s.name === referenced)
            ? `${referenced} is not in this application's secret group or default: insert another secret or type a value.`
            : undefined
        const problem = problems?.[input.name] ?? unresolved
        const set = (next: string) =>
          secret
            ? onSecretsChange({ ...secrets, [input.name]: next })
            : onValuesChange({ ...values, [input.name]: next })
        const stored = Boolean(storedInputs?.includes(input.name))
        return (
          <Field key={input.name} data-invalid={Boolean(problem)}>
            <FieldLabel htmlFor={id}>
              {input.label}
              {!input.required && !secret && (
                <span className="font-normal text-muted-foreground"> (optional)</span>
              )}
            </FieldLabel>
            {input.type === "select" ? (
              <Select
                items={input.options.map((o) => ({ value: o, label: o }))}
                value={value || null}
                onValueChange={(next) => set(next ?? "")}
                disabled={disabled}
              >
                <SelectTrigger id={id} className="w-full" aria-invalid={Boolean(problem)}>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {input.options.map((o) => (
                    <SelectItem key={o} value={o}>
                      {o}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            ) : input.type === "text" && input.options.length > 0 ? (
              <SuggestionInput
                id={id}
                value={value}
                onChange={set}
                options={input.options}
                placeholder={input.default ?? ""}
                image={input.name === VERSION_INPUT}
                invalid={Boolean(problem)}
                disabled={disabled}
              />
            ) : secret ? (
              <SecretInput
                id={id}
                value={value}
                onChange={set}
                placeholder={
                  editing
                    ? stored
                      ? "Unchanged (stored encrypted on this app)"
                      : "Unchanged"
                    : `Generated (${input.generate ?? ""} characters)`
                }
                invalid={Boolean(problem)}
                disabled={disabled}
                workspaceSecrets={workspaceSecrets}
                secretGroups={secretGroups}
                reveal={editing && stored && onReveal ? () => onReveal(input.name) : undefined}
              />
            ) : (
              <Input
                id={id}
                type={input.type === "number" ? "number" : "text"}
                autoComplete="off"
                min={input.min ?? undefined}
                max={input.max ?? undefined}
                placeholder={input.default ?? ""}
                value={value}
                disabled={disabled}
                aria-invalid={Boolean(problem)}
                onChange={(e) => set(e.target.value)}
              />
            )}
            {input.description && (
              <FieldDescription className="text-xs">{input.description}</FieldDescription>
            )}
            {problem && <FieldError>{problem}</FieldError>}
          </Field>
        )
      })}
    </div>
  )
}

/** An image tag that moves to every new release: the version input warns about it. */
const LATEST_TAG = "latest"

/**
 * A text input with suggestions (`options`): pick one or type any value; the Api checks it with the input's pattern.
 * A typed value is offered as an item of its own ("Use …"). For an image tag, the hint says what each choice pulls.
 */
function SuggestionInput({
  id,
  value,
  onChange,
  options,
  placeholder,
  image,
  invalid,
  disabled,
}: {
  id: string
  value: string
  onChange: (value: string) => void
  options: string[]
  placeholder: string
  image: boolean
  invalid: boolean
  disabled?: boolean
}) {
  const typed = value.trim()
  const custom = typed.length > 0 && !options.includes(typed)
  const items = [...options, ...(custom ? [typed] : [])]
  return (
    <>
      <Combobox
        items={items}
        value={typed || null}
        onValueChange={(v) => onChange((v as string | null) ?? "")}
        inputValue={value}
        onInputValueChange={onChange}
        disabled={disabled}
      >
        <ComboboxInput
          id={id}
          className="w-full"
          placeholder={placeholder}
          autoComplete="off"
          spellCheck={false}
          aria-invalid={invalid}
        />
        <ComboboxContent>
          <ComboboxEmpty>Type a value.</ComboboxEmpty>
          <ComboboxList>
            {(item: string) => (
              <ComboboxItem key={item} value={item}>
                {item === typed && custom ? (
                  <span>
                    Use <span className="font-mono font-semibold">{item}</span>
                  </span>
                ) : (
                  <span className="font-mono">{item}</span>
                )}
              </ComboboxItem>
            )}
          </ComboboxList>
        </ComboboxContent>
      </Combobox>
      {image && typed === LATEST_TAG ? (
        <FieldDescription className="text-xs text-warning">
          Every apply pulls the newest image: a new major version can fail to start on the existing
          data.
        </FieldDescription>
      ) : image && custom ? (
        <FieldDescription className="text-xs">Custom tag, pulled as typed.</FieldDescription>
      ) : null}
    </>
  )
}

/**
 * A secret input: masked while it holds a value, shown as text when it is a `${{ secrets.NAME }}` reference. "Insert
 * secret" replaces the value with a reference. A stored value (edit) can be shown or copied: both ask the Api, which
 * audits it; the value stays in this component only.
 */
function SecretInput({
  id,
  value,
  onChange,
  placeholder,
  invalid,
  disabled,
  workspaceSecrets,
  secretGroups,
  reveal,
}: {
  id: string
  value: string
  onChange: (value: string) => void
  placeholder: string
  invalid: boolean
  disabled?: boolean
  workspaceSecrets?: WorkspaceSecret[]
  secretGroups?: SecretGroupBinding
  reveal?: () => Promise<string>
}) {
  const [revealed, setRevealed] = useState<string | null>(null)
  const [showing, setShowing] = useState(false)
  const [loading, setLoading] = useState(false)
  const { copied, copy } = useCopy()
  const load = async () => {
    if (revealed !== null) return revealed
    setLoading(true)
    try {
      const next = await reveal!()
      setRevealed(next)
      return next
    } finally {
      setLoading(false)
    }
  }
  // The stored value is shown read-only in place of the empty field; typing replaces it.
  const showStored = Boolean(reveal) && showing && revealed !== null && !value
  return (
    // The field, then its actions as icon buttons of one size: show, copy, insert secret.
    <div className="flex items-center gap-1.5">
      <Input
        id={id}
        className="flex-1"
        type={isSecretReference(value) || showStored ? "text" : "password"}
        autoComplete="new-password"
        placeholder={placeholder}
        value={showStored ? revealed! : value}
        readOnly={showStored}
        disabled={disabled}
        aria-invalid={invalid}
        onChange={(e) => onChange(e.target.value)}
      />
      {reveal && !value && (
        <>
          <IconButton
            icon={showing ? "hide" : "show"}
            label={showing ? "Hide the stored value" : "Show the stored value"}
            loading={loading}
            disabled={disabled}
            onClick={() => {
              if (showing) setShowing(false)
              else void load().then(() => setShowing(true))
            }}
          />
          <IconButton
            icon={copied ? "copied" : "copy"}
            label="Copy the stored value"
            disabled={disabled || loading}
            onClick={() => void load().then((v) => copy(v))}
          />
        </>
      )}
      {workspaceSecrets && (
        <SecretPicker
          variant="icon"
          secrets={workspaceSecrets}
          onInsert={onChange}
          disabled={disabled}
          groups={secretGroups}
        />
      )}
    </div>
  )
}
