@AGENTS.md

## Claude Code

- Topic rules load automatically from `.claude/rules/` when you touch matching files. Keep them in sync with
  `AGENTS.md`; if two instructions conflict, fix the files rather than picking one.
- When a decision in a conversation changes a convention, update `AGENTS.md` or the matching rule file, and
  `docs/developer-guide/` when it states the rule, in the same change, and update `docs/roadmap.md` if it contradicts
  the new decision.
- Use the `convention-reviewer` subagent (`.claude/agents/`) to check a change against these conventions **only when
  the user asks for a review** (it costs a fresh context each time); otherwise read your own diff against the rules.
- Project skills in `.claude/skills/`: `verify-change` before reporting a change done, `security-item` for a `SEC-xx`
  item of `docs/security.md`. Skills hold steps and their order; commands and rules stay in `AGENTS.md` /
  `.claude/rules/` and skills point to them, never copy them.
- `.claude/settings.json` (committed) denies `git commit`, `push`, `merge`, `tag` and `rebase`, so the "Git" rule of
  `AGENTS.md` is enforced, not only written (a deny in any settings file wins; no local file can allow it again).
  It also turns on the `superpowers` plugin, installed once per clone (`docs/developer-guide/setup.md` "Coding agents").
- The .NET SDK is installed at `~/.dotnet` and may not be on `PATH`; use `~/.dotnet/dotnet` if `dotnet` is missing.
