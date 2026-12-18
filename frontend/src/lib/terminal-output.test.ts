import { describe, expect, it } from "vitest"

import { logLineForDisplay } from "./terminal-output"

/* eslint-disable no-control-regex -- matching control characters is the point */
const COLOUR = /\x1b\[[0-9;:]*m/g
const CONTROL = /[\x00-\x08\x0b-\x1f\x7f-\x9f]/
/* eslint-enable no-control-regex */

/** docs/security.md SEC-53: remote output in the run log keeps its colours and nothing else. */
describe("logLineForDisplay", () => {
  it.each([
    ["clear screen, 7-bit CSI", "a\x1b[2Jb", "ab"],
    ["cursor up to rewrite a line", "a\x1b[1Ab", "ab"],
    ["private mode, alternate screen", "a\x1b[?1049hb", "ab"],
    [
      "hyperlink, 7-bit OSC 8 ended by BEL",
      "\x1b]8;;javascript:alert(1)\x07click\x1b]8;;\x07",
      "click",
    ],
    ["title, OSC ended by ST", "a\x1b]0;title\x1b\\b", "ab"],
    ["carriage return over the line", "ok\rFAILED", "okFAILED"],
    ["save and restore the cursor", "\x1b7a\x1b8", "a"],
    ["character set switch", "a\x1b(Bb", "ab"],
    ["clear screen, 8-bit CSI", "a\x9b2Jb", "ab"],
    ["colour, 8-bit CSI (only the 7-bit form is kept)", "a\x9b31mb", "ab"],
    ["hyperlink, 8-bit OSC 8", "\x9d8;;javascript:alert(1)\x07click\x9d8;;\x9c", "click"],
    ["soft reset, CSI with an intermediate", "a\x1b[!pb", "ab"],
    ["cursor style, CSI with a space", "a\x1b[2 qb", "ab"],
    ["colour with an intermediate", "a\x1b[1$mb", "ab"],
    ["unterminated OSC", "a\x1b]0;title", "a"],
    ["unterminated 8-bit DCS", "a\x90q#0;2", "a"],
    ["unfinished CSI at the end", "a\x1b[12", "a"],
    ["device control string", "a\x1bPq#0;2;0;0;0\x1b\\b", "ab"],
    ["bell, backspace, DEL, NEL", "a\x07\x08\x7f\x85b", "ab"],
    ["ESC at the end", "a\x1b", "a"],
  ])("drops %s", (_, text, shown) => {
    const result = logLineForDisplay(text)
    expect(result.replace(COLOUR, "")).not.toMatch(CONTROL)
    expect(result).toBe(shown)
  })

  it.each([
    ["basic colours", "\x1b[31mred\x1b[0m plain"],
    ["reset without parameters", "\x1b[mplain"],
    ["256 colours", "\x1b[38;5;208morange\x1b[0m"],
    ["true colour with colons", "\x1b[38:2::255:0:0mred\x1b[0m"],
    ["tabs and line feeds", "a\tb\nc"],
    ["Vietnamese, Arabic and emoji", "Đã cài xong مرحبا 👩\u200d💻 🚀"],
  ])("keeps %s", (_, text) => {
    expect(logLineForDisplay(text)).toBe(text)
  })
})
