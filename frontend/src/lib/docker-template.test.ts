import { describe, expect, it } from "vitest"

import { secretPlaceholder } from "@/lib/docker-template"

describe("secretPlaceholder", () => {
  it("says a generated secret is generated on create", () => {
    expect(secretPlaceholder({ required: false, generate: 32 }, false, false)).toBe(
      "Generated (32 characters)"
    )
  })

  it("says a required secret must be typed on create (never generated)", () => {
    expect(secretPlaceholder({ required: true, generate: null }, false, false)).toBe(
      "Required: a value or ${{ secrets.NAME }}"
    )
  })

  it.each([
    [true, "Unchanged (stored encrypted on this app)"],
    [false, "Unchanged"],
  ])("keeps the value on edit (stored %s)", (stored, text) => {
    expect(secretPlaceholder({ required: true, generate: null }, true, stored)).toBe(text)
    expect(secretPlaceholder({ required: false, generate: 16 }, true, stored)).toBe(text)
  })
})
