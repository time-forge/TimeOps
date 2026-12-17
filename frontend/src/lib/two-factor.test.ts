import { describe, expect, it } from "vitest"

import { appCodeSchema, secondFactorProblem, secondFactorRequest } from "@/lib/two-factor"

describe("appCodeSchema", () => {
  it.each(["123456", "123 456", "123 456", " 123456\t"])("reads %j as 123456", (typed) => {
    expect(appCodeSchema.parse(typed)).toBe("123456")
  })

  it.each(["", "12345", "1234567", "12345a"])("refuses %j", (typed) => {
    expect(appCodeSchema.safeParse(typed).success).toBe(false)
  })
})

describe("secondFactorProblem", () => {
  it("wants 6 digits from the app", () => {
    expect(secondFactorProblem("app", "123 456")).toBeNull()
    expect(secondFactorProblem("app", "ABCD-EFGH")).toBe("Enter the 6 digits shown in the app.")
  })

  it("wants any recovery code, the Api knows its format", () => {
    expect(secondFactorProblem("recovery", "abcd")).toBeNull()
    expect(secondFactorProblem("recovery", "  ")).toBe("Enter a recovery code.")
  })
})

describe("secondFactorRequest", () => {
  it("puts the code in the field of its mode", () => {
    expect(secondFactorRequest("app", "123 456")).toEqual({ code: "123456" })
    expect(secondFactorRequest("recovery", " abcd-efgh ")).toEqual({ recoveryCode: "abcd-efgh" })
  })
})
