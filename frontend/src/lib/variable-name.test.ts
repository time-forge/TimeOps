import { describe, expect, it } from "vitest"

import { variableReference, variableValueProblem } from "@/lib/variable-name"

describe("variable references and values (the Api's VariableValidation)", () => {
  it("writes the reference the Api accepts", () =>
    expect(variableReference("API_URL")).toBe("${{ vars.API_URL }}"))

  it.each(["", "a\rb", "a\u0000b", "a\u0085b", "x ${{ secrets.DB }}", "é".repeat(2001)])(
    "refuses %j",
    (value) => expect(variableValueProblem(value)).not.toBeNull()
  )

  it.each(["a\tb\nc", " ", "é".repeat(2000), "${HOME} {{ x }}", "<b>"])("accepts %j", (value) =>
    expect(variableValueProblem(value)).toBeNull()
  )
})
