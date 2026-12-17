import { ShieldCheck } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import type { SecondFactorMode } from "@/lib/two-factor"

const TEXT = {
  app: {
    label: "Code from your app",
    placeholder: "123 456",
    hint: "Open your authenticator app and type the 6 digits for TimeOps.",
    other: "Use a recovery code",
  },
  recovery: {
    label: "Recovery code",
    placeholder: "XXXX-XXXX-XXXX-XXXX",
    hint: "One of the codes you saved when you set this up. Each works once.",
    other: "Use the code from your app",
  },
} as const

/** The second factor of sign-in and of two-factor changes: the app's code, or a recovery code instead. */
export function SecondFactorField({
  id,
  mode,
  onModeChange,
  error,
  ...input
}: {
  id: string
  mode: SecondFactorMode
  onModeChange: (mode: SecondFactorMode) => void
  error?: { message?: string }
} & Omit<React.ComponentProps<typeof InputGroupInput>, "id">) {
  const text = TEXT[mode]
  return (
    <Field data-invalid={Boolean(error)}>
      <FieldLabel htmlFor={id}>{text.label}</FieldLabel>
      <InputGroup>
        <InputGroupAddon>
          <ShieldCheck />
        </InputGroupAddon>
        <InputGroupInput
          // A new input per mode: phones pick the keyboard when it gets the focus.
          key={mode}
          id={id}
          className="font-mono"
          placeholder={text.placeholder}
          inputMode={mode === "app" ? "numeric" : "text"}
          autoComplete={mode === "app" ? "one-time-code" : "off"}
          autoCapitalize="characters"
          spellCheck={false}
          aria-invalid={Boolean(error)}
          {...input}
        />
      </InputGroup>
      <FieldError errors={[error]} />
      <FieldDescription className="text-xs">{text.hint}</FieldDescription>
      <Button
        type="button"
        variant="link"
        className="h-auto w-fit! p-0 text-xs"
        onClick={() => onModeChange(mode === "app" ? "recovery" : "app")}
      >
        {text.other}
      </Button>
    </Field>
  )
}
