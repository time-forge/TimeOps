---
name: verify-change
description: Checks a TimeOps change before it is reported as done - builds, runs the test suites of every part the change touches (backend on SQLite, Postgres too when the schema or queries change; frontend; desktop), then checks the docs. Use before saying a change is finished, fixed or passing.
---

# Verify a change

This skill holds the order of the checks and how to report them. The commands and rules live in the files it names:
read them when you get to that step (a path-scoped rule may not be loaded yet), never from memory.

## 1. Find the parts touched

Run `git status --short` and sort the paths:

| Path | Part | Read |
|---|---|---|
| `backend/**` | backend | `AGENTS.md` "Commands", `.claude/rules/testing.md`, `.claude/rules/database.md` |
| `frontend/**` | frontend | `AGENTS.md` "Commands", `.claude/rules/frontend.md` (its check commands) |
| `desktop/**`, `deploy/desktop/**` | desktop | `AGENTS.md` "Commands", `.claude/rules/desktop.md` |
| docs, `.claude/**`, `*.md` only | nothing to run | read the change: links, names, files it mentions exist |

A part not touched is not run.

## 2. Run the checks of each part touched

- Build and test with the commands of the files above: the whole suite of each part touched, once, at the end (while
  working, run only the tests of what you change: `--filter-class`, `--project`).
- Backend runs on SQLite. Add Postgres when the change touches the schema or how data is queried: entities, EF
  configurations, migrations, repositories (`Infra/Repos/`), raw SQL. A release (`release.yml`) runs both; CI
  (`ci.yml`) only when run by hand. Say in the report what you left to the release.
- Plain `dotnet test`: code coverage only when the user asks for it (`AGENTS.md` "Commands").
- Read the totals of every run (total, failed, skipped). Skipped tests that need Docker or SSH are expected; anything
  else is not.
- Every failure is reported by name, also when the change did not cause it. Never call a run green from its last lines.
- Schema changed: check what `database.md` asks of a migration. Security change: the trait and the security filter of
  `testing.md`. Api contract changed: the generated frontend types of `frontend.md`.

## 3. Conventions and docs

- Read your own diff against `AGENTS.md` and the rules it touches. Run the `convention-reviewer` subagent only when the
  user asks for a review (`CLAUDE.md`); then handle what it finds, or say why a point does not apply.
- Check the docs the change makes wrong are updated in the same change (`CLAUDE.md` "Claude Code", and `AGENTS.md`
  for `docs/user-guide/` and `docs/security.md`).

## 4. Report

Per part: the commands run and their result (totals, or failures by name). Then what was not run and why (for
example "Postgres: left to the release, no schema or query change"). The change
is done only when every part touched is green; otherwise say what is red. Never commit (`AGENTS.md` "Git").
