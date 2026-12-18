# SEC-53 plan

Spec: `docs/superpowers/specs/2026-12-18-terminal-escapes-design.md`. Tests first; each check is switched off once to
see its tests red.

## Task 1: run log filter

1. `run-log.test.tsx` (written in the audit): 6 cases red.
2. `lib/terminal-output.ts` `logLineForDisplay` (allowlist), used by `RunLog`; `terminal-output.test.ts` with the same
   cases plus colours kept. Green.

## Task 2: console log

1. `SecurityTest/Injection/SafeConsoleFormatterTests` (integration test project, which references the Api; a unit test over a `StringWriter`): ESC, OSC 52, `\r`, C1 in a message and in an exception
   are written as `\uXXXX`; `\n` keeps the indent; layout as before. Red (formatter missing).
2. `SafeConsoleFormatter` registered in `Program.cs`. Green.

## Task 3: finish

`verify-change` (backend SQLite and Postgres, frontend), `convention-reviewer`, a fresh reviewer ("find another way
past this fix"); `docs/security.md` SEC-53 done; `.claude/rules/secure-coding.md` "Logs and terminals" and
`.claude/rules/frontend.md` "Realtime" name the filter and the formatter, and that a `linkHandler` keeps `allowNonHttpProtocols` off.
