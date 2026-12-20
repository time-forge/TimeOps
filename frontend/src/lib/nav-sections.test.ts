import { afterEach, describe, expect, it } from "vitest"

import { NAV_SECTIONS_STORAGE_KEY, readOpenSections, saveSectionOpen } from "@/lib/nav-sections"

afterEach(() => localStorage.clear())

describe("open sidebar sections", () => {
  it("starts with none open", () => {
    expect(readOpenSections()).toEqual([])
  })

  it("remembers a section opened and forgets it when closed", () => {
    saveSectionOpen("Configuration", true)
    saveSectionOpen("Administration", true)
    expect(readOpenSections()).toEqual(["Configuration", "Administration"])

    saveSectionOpen("Configuration", false)
    expect(readOpenSections()).toEqual(["Administration"])
  })

  it("ignores a stored value that is not a list of names", () => {
    for (const stored of ["not json", "{}", '"Configuration"', "[1, null]", "null"]) {
      localStorage.setItem(NAV_SECTIONS_STORAGE_KEY, stored)
      expect(readOpenSections()).toEqual([])
    }
  })
})
