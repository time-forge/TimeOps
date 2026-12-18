const ESC = 0x1b
const BEL = 0x07
const DEL = 0x7f
const TAB = 0x09
const LF = 0x0a
const C1_FIRST = 0x80
const C1_LAST = 0x9f
const C1_CSI = 0x9b
const C1_ST = 0x9c
/** 8-bit DCS, SOS, OSC, PM, APC: strings that run until a terminator. */
const C1_STRINGS = new Set([0x90, 0x98, 0x9d, 0x9e, 0x9f])
/** The character after ESC that opens such a string: DCS `P`, SOS `X`, OSC `]`, PM `^`, APC `_`. */
const ESC_STRINGS = new Set(["P", "X", "]", "^", "_"])
const CSI_OPEN = "["
const ST_FINAL = "\\"
const COLOUR_FINAL = "m"
const COLOUR_PARAMS = /^[0-9;:]*$/

const inRange = (code: number, low: number, high: number) => code >= low && code <= high

/** End of a CSI body that starts at `from`: parameters, intermediates, then one final byte (-1 when there is none). */
function csiEnd(text: string, from: number) {
  let i = from
  while (i < text.length && inRange(text.charCodeAt(i), 0x30, 0x3f)) i++
  const paramsEnd = i
  while (i < text.length && inRange(text.charCodeAt(i), 0x20, 0x2f)) i++
  const final = i < text.length && inRange(text.charCodeAt(i), 0x40, 0x7e) ? i : -1
  return { paramsEnd, intermediates: i > paramsEnd, final }
}

/** Index after the terminator (BEL, ST or ESC \) of a string that starts at `from`, or the end of the text. */
function stringEnd(text: string, from: number) {
  for (let i = from; i < text.length; i++) {
    const code = text.charCodeAt(i)
    if (code === BEL || code === C1_ST) return i + 1
    if (code === ESC && text[i + 1] === ST_FINAL) return i + 2
  }
  return text.length
}

/**
 * A line of remote output (a server, a build, a chart) as the read-only run log shows it: colours only
 * (docs/security.md SEC-53). Says what is kept rather than what is removed: a colour sequence in its exact form
 * `ESC [ <digits ; :> m`, tabs and line feeds, and every printable character. Every other sequence goes whole, in its
 * 7-bit and 8-bit forms (CSI with any parameters and intermediates, OSC / DCS / SOS / PM / APC strings up to their
 * terminator or the end of the line, any other `ESC x`), then every C0 and C1 control left. So a server cannot move the
 * cursor to rewrite earlier lines, clear the screen, leave a string open that swallows later lines, or show a link.
 * One pass, no regular expression over the text.
 */
export function logLineForDisplay(text: string): string {
  let out = ""
  let i = 0
  while (i < text.length) {
    const code = text.charCodeAt(i)
    if (code === ESC) {
      const next = text[i + 1]
      if (next === CSI_OPEN) {
        const csi = csiEnd(text, i + 2)
        if (csi.final < 0) {
          i = csi.paramsEnd // an unfinished CSI: drop what was read, look at the rest as text
          continue
        }
        const params = text.slice(i + 2, csi.paramsEnd)
        if (!csi.intermediates && text[csi.final] === COLOUR_FINAL && COLOUR_PARAMS.test(params))
          out += text.slice(i, csi.final + 1)
        i = csi.final + 1
      } else if (next !== undefined && ESC_STRINGS.has(next)) {
        i = stringEnd(text, i + 2)
      } else {
        // ESC, optional intermediates (`ESC ( B`), one final byte.
        i++
        while (i < text.length && inRange(text.charCodeAt(i), 0x20, 0x2f)) i++
        if (i < text.length && inRange(text.charCodeAt(i), 0x30, 0x7e)) i++
      }
    } else if (code === C1_CSI) {
      const csi = csiEnd(text, i + 1)
      i = csi.final < 0 ? csi.paramsEnd : csi.final + 1
    } else if (C1_STRINGS.has(code)) {
      i = stringEnd(text, i + 1)
    } else if (
      (code < 0x20 && code !== TAB && code !== LF) ||
      code === DEL ||
      inRange(code, C1_FIRST, C1_LAST)
    ) {
      i++
    } else {
      out += text[i]
      i++
    }
  }
  return out
}
