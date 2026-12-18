---
name: security-item
description: Works through one item of the TimeOps security plan (docs/security.md, SEC-xx) - audit, attack tests, spec and plan, fix after approval, proof that the tests catch the hole, and the result recorded in docs/security.md. Use when the user asks to review, audit or fix a SEC-xx item.
argument-hint: SEC-xx
---

# Work through a security item

One item at a time. Read `.claude/rules/secure-coding.md` first: its layers, its injection rules and its table of
what to try are the checklist of this procedure. Never commit (`AGENTS.md`, "Git").

## 1. Audit before anything else

1. Read the item in `docs/security.md` and set it to `[~]`.
2. Find every place the item covers: where a value from outside enters, every layer it passes (form, Api validator,
   engine), and where it ends up (command, path, URL, SQL, template, page).
3. For each place, list how a hostile value could be used there (the table "Value reaches → Try" of
   `secure-coding.md`). Cover different ways in, not spellings of the same one.
4. Write those as tests and run them. A **failing** test is a hole found; a passing one is a way that is closed today.
   Engine tests assert that nothing ran (no command, file or connection); Api tests expect 400 at the field. All carry
   `[Trait(TestTraits.Category, TestTraits.Security)]`.
5. Report to the user: holes found (with the test that proves each), places checked and safe, and why. Stop here when
   the user only asked for an audit.

## 2. Spec and plan

When there is something to fix, write before any code:

- **Spec** `docs/superpowers/specs/YYYY-MM-DD-<topic>-design.md`: the hole, how an attacker uses it, what the fix
  does, **which mechanism stops which attack**, what is out of scope and why.
- **Plan** `docs/superpowers/plans/YYYY-MM-DD-<topic>.md`: tasks with the failing tests first, files, rule names.

Ask the user to approve both. No fix before the approval. A change to existing behaviour or wide impact is said
plainly (`AGENTS.md`: keep the impact small, ask when unsure).

## 3. Fix

- Fix in the engine first (the real barrier, checked on every use, so stored values are covered), then the Api
  validator, then the form; Api and engine share one rule owned by the engine (`SourceRules`, `ChartRules`).
- Say what is allowed; refuse, never repair a hostile value.
- Keep valid values close to the limit passing (a test for each), so honest users are not refused.

## 4. Prove the tests catch it

For each check added, switch it off on purpose, run the tests, see them fail, put it back. With several layers, switch
off one at a time and say which tests still hold. Then run the `verify-change` skill.

## 5. Review

Run the `convention-reviewer` subagent, and give a fresh reviewer the spec, the diff and the question "find another way
past this fix". Fix what holds up, add its test, repeat step 4 for it.

## 6. Record the result

Update the item in `docs/security.md` in the same change:

```markdown
- [x] **SEC-xx Title** · S · spec `docs/superpowers/specs/<file>` · done YYYY-MM-DD
  <original description>
  Audit YYYY-MM-DD: **hole** in <place>. <How it was used, one or two sentences.> Fixed in `<Type>`: <what the check
  does>. Tests in `<file>` (`<names>`); with each check switched off on purpose, <what still holds>. Checked and safe:
  <places and why>.
```

No hole found: `Audit YYYY-MM-DD: no hole.` with the places checked. A hole found but not fixed: a new `SEC-xx` at the
end of its section, and the user is told. Also update the rule file of the area (`.claude/rules/`) when the fix adds
a rule others must follow.

## 7. Hand over

Tell the user: holes found and fixed, tests added, results of the suites, what remains, and the files changed, ready to
commit.
