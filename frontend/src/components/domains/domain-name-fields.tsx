import type { UseFormRegisterReturn } from "react-hook-form"
import type { FieldError as FormFieldError } from "react-hook-form"

import type { BaseDomain } from "@/@types/models"
import { Checkbox } from "@/components/ui/checkbox"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { CUSTOM_SUFFIX, HOSTNAME_MAX } from "@/lib/domain"

/** Domain: a name under a base domain of the host (suffix select) or a custom domain. */
export function DomainHostnameField({
  id,
  example,
  baseDomains,
  suffix,
  onSuffixChange,
  input,
  error,
}: {
  id: string
  /** A label shown as placeholder ("shop" → "shop.example.com" for a custom domain). */
  example: string
  baseDomains: BaseDomain[]
  suffix: string
  onSuffixChange: (suffix: string) => void
  input: UseFormRegisterReturn
  error?: FormFieldError
}) {
  const suffixItems = [
    ...baseDomains.map((b) => ({ value: b.name, label: `.${b.name}` })),
    { value: CUSTOM_SUFFIX, label: "Custom domain" },
  ]
  return (
    <Field data-invalid={Boolean(error)}>
      <FieldLabel htmlFor={id}>Domain</FieldLabel>
      <div className="flex gap-2">
        <Input
          id={id}
          maxLength={HOSTNAME_MAX}
          placeholder={suffix === CUSTOM_SUFFIX ? `${example}.example.com` : example}
          className="min-w-0 flex-1 font-mono"
          aria-invalid={Boolean(error)}
          {...input}
        />
        {baseDomains.length > 0 && (
          <Select
            items={suffixItems}
            value={suffix}
            onValueChange={(value) => onSuffixChange(value ?? CUSTOM_SUFFIX)}
          >
            <SelectTrigger className="w-52 font-mono" aria-label="Base domain">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {suffixItems.map((item) => (
                <SelectItem
                  key={item.value}
                  value={item.value}
                  className={item.value === CUSTOM_SUFFIX ? undefined : "font-mono"}
                >
                  {item.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        )}
      </div>
      <FieldDescription>
        {suffix === CUSTOM_SUFFIX
          ? "A hostname only (no https://). Create its DNS record (A / AAAA) to this Docker host."
          : "A name under the base domain: its wildcard DNS record already points here."}
      </FieldDescription>
      <FieldError errors={[error]} />
    </Field>
  )
}

/** HTTPS (Let's Encrypt) and HSTS, which needs HTTPS. */
export function DomainHttpsFields({
  idPrefix,
  https,
  hsts,
  onHttpsChange,
  onHstsChange,
}: {
  idPrefix: string
  https: boolean
  hsts: boolean
  onHttpsChange: (https: boolean) => void
  onHstsChange: (hsts: boolean) => void
}) {
  return (
    <>
      <Field orientation="horizontal">
        <Checkbox
          id={`${idPrefix}-https`}
          checked={https}
          onCheckedChange={(checked) => onHttpsChange(checked === true)}
        />
        <FieldLabel htmlFor={`${idPrefix}-https`} className="font-normal">
          HTTPS with a Let&apos;s Encrypt certificate (HTTP redirects to HTTPS)
        </FieldLabel>
      </Field>
      <Field orientation="horizontal">
        <Checkbox
          id={`${idPrefix}-hsts`}
          checked={https && hsts}
          disabled={!https}
          onCheckedChange={(checked) => onHstsChange(checked === true)}
        />
        <div className="space-y-1">
          <FieldLabel htmlFor={`${idPrefix}-hsts`} className="font-normal">
            Tell browsers to always use HTTPS (HSTS, one year)
          </FieldLabel>
          <FieldDescription>
            Turn on once the certificate is issued. Browsers that visited keep using HTTPS for a
            year, even if you turn HTTPS off, and refuse a broken certificate.
          </FieldDescription>
        </div>
      </Field>
    </>
  )
}
