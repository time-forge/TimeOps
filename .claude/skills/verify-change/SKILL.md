---
name: verify-change
description: Checks a TimeOps change before it is reported as done - builds, runs the test suites of every part the change touches (backend on SQLite and Postgres, frontend, desktop), then the convention review. Use before saying a change is finished, fixed or passing.
---

# Verify a change

Run the checks of every part the change touches, read their output, and report what ran and what it showed. A part
not touched is not run; say which parts were skipped and why. Never commit (`AGENTS.md`, "Git").

## 1. Find the parts touched

```bash
git status --short
```

| Path | Part |
|---|---|
| `backend/**` | backend |
| `frontend/**` | frontend |
| `desktop/**`, `deploy/desktop/**` | desktop |
| docs, `.claude/**`, `*.md` only | nothing to run; check links and names by reading |

## 2. Backend

The SDK may not be on `PATH`: use `~/.dotnet/dotnet`.

```bash
cd backend
~/.dotnet/dotnet build TimeOps.slnx
~/.dotnet/dotnet test --solution TimeOps.slnx
TIMEOPS_TEST_DB_PROVIDER=postgres ~/.dotnet/dotnet test --solution TimeOps.slnx
```

- Both providers, always when the change touches entities, configurations, migrations, repositories or queries; for
  other backend changes too unless the user says otherwise. Postgres needs a local server (`appsettings.test.json`).
- Read the totals (total, failed, skipped) of each run. Skipped tests need Docker or SSH on purpose; anything failed is
  reported by name, also when the change did not cause it.
- Migrations: one per provider, both added in the same change (`.claude/rules/database.md`), and `docs/database.md`
  updated with the schema.
- A security change: also run `--filter-trait "Category=Security"` and check the new tests carry the trait.

## 3. Frontend

```bash
cd frontend
pnpm lint && pnpm typecheck && pnpm test && pnpm build
pnpm exec prettier --check "src/**/*.{ts,tsx,css}"
```

When an Api contract changed, the generated types (`src/@types/api.gen.ts`) must match it (`pnpm gen:api` against a
running Api).

## 4. Desktop

```bash
cd desktop/src-tauri && cargo test
```

`-- --include-ignored` also runs the tests with the real Api; it needs the sidecar built (`AGENTS.md`, "Commands").

## 5. Conventions and docs

- Run the `convention-reviewer` subagent on the change and handle what it finds, or say why a point does not apply.
- Docs updated in the same change where the change makes them wrong: `AGENTS.md` / `.claude/rules/`, `docs/roadmap.md`,
  `docs/user-guide/` (a user-facing flow), `docs/security.md` (a `SEC-xx` item).

## 6. Report

Per part: the commands run and their result (totals, or the failures by name). Then what was not run and why. Only
call the change done when every part touched is green; otherwise say what is red.
