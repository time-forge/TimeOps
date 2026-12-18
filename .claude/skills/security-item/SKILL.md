---
name: security-item
description: Works through one item of the TimeOps security plan (docs/security.md, SEC-xx) - audit, attack tests, spec and plan, fix after approval, proof that the tests catch the hole, and the result recorded in docs/security.md. Use when the user asks to review, audit or fix a SEC-xx item.
argument-hint: SEC-xx
---

# Work through a security item

This skill holds the steps and their order. The rules live elsewhere; read them before step 1:

- `.claude/rules/secure-coding.md`: the three layers, how to fix, how to test, and the table of what to try.
- `.claude/rules/testing.md`: the security trait and where security tests go.
- `docs/security.md`: the item, the status marks and the rules of that file.
- The rule file of the area the item touches (`.claude/rules/`).

One item at a time. Never commit (`AGENTS.md` "Git").

## 1. Audit

1. Set the item to in progress in `docs/security.md`.
2. Find every place the item covers: where the value enters, each layer it passes, where it ends up.
3. For each place, write the attack tests `secure-coding.md` "Tests: think like the attacker" asks for, and run them.
   A failing test is a hole found.
4. Report to the user: holes found (with the test that proves each), places checked and safe, and why. Stop here when
   the user asked only for an audit.

## 2. Spec and plan, then wait

When there is something to fix, before any code:

- **Spec** `docs/superpowers/specs/YYYY-MM-DD-<topic>-design.md`: the hole, how an attacker uses it, what the fix
  does, **which mechanism stops which attack**, what is out of scope and why.
- **Plan** `docs/superpowers/plans/YYYY-MM-DD-<topic>.md`: tasks with the failing tests first.

Ask the user to approve both. No fix before the approval; say plainly what existing behaviour changes.

## 3. Fix

Fix as `secure-coding.md` "Where to check" says, until the attack tests pass and the honest values close to the limit
still do.

## 4. Prove the tests catch it

Switch off each check added, one at a time, run the tests, see them fail, put it back. Note which tests still hold
with each layer off. Then run the `verify-change` skill.

## 5. Review

Give a fresh reviewer the spec, the diff and the question "find another way past this fix". Run the
`convention-reviewer` subagent only when the user asks for a review (`CLAUDE.md`). For each finding that holds: a
test, the fix, step 4 again.

## 6. Record the result

Update the item in `docs/security.md` in the same change, in this form:

```markdown
- [x] **SEC-xx Title** · S · spec `docs/superpowers/specs/<file>` · done YYYY-MM-DD
  <original description>
  Audit YYYY-MM-DD: **hole** in <place>. <How it was used.> Fixed in `<Type>`: <what the check does>. Tests in
  `<file>` (`<names>`); with each check switched off on purpose, <what still holds>. Checked and safe: <places, why>.
```

No hole: `Audit YYYY-MM-DD: no hole.` with the places checked. A hole found but not fixed: a new id as
`docs/security.md` says, and the user is told. A fix that adds a rule others must follow goes into the area's rule file.

## 7. Hand over

Tell the user: holes found and fixed, tests added, suite results, what remains, and the files changed.
