---
paths:
  - "backend/Core/TimeOps.Security/**"
  - "backend/Core/TimeOps.Security.AspNetCore/**"
  - "backend/Tests/TimeOps.Security.Tests/**"
  - "backend/Src/**/SecurityRules/**"
  - "backend/Tests/TimeOps.IntegrationTests/FeatureTests/SecurityTest/Rules/**"
---

# Security library rules

Reporting a vulnerability: [SECURITY.md](https://github.com/time-forge/TimeOps/blob/main/SECURITY.md). Keep this link:
OpenSSF Scorecard looks the policy up by file name, in any folder, and scores the first match, which is this file.

Rules for all code (injection, XSS, SSRF, …): `secure-coding.md`. This file is only about the protection library.

Design: `docs/superpowers/specs/2026-12-17-security-rules-design.md`; plan: `docs/security.md` (SEC-40, SEC-45, SEC-42).

- **What belongs here:** what protects incoming requests and outgoing connections, knows no database and nothing of
  TimeOps; and the pure part of two-factor codes (`TwoFactor/`: computing and checking, spec
  `2026-12-17-two-factor-design.md`); and the display-text rule (`Input/DisplayTextValidator`: which characters a name people
  read may hold, SEC-54), so the library's own rule names and the Application's validators share it. **What does not:**
  secrets and the master key, the sign-in flow, roles and permissions, SSH, anything stored.
- `TimeOps.Security`: no TimeOps project, no NuGet package, no ASP.NET. `TimeOps.Security.AspNetCore`: only `TimeOps.Security` and
  the ASP.NET framework. Neither uses reflection (`IsAotCompatible`). What Application or Infra needs goes in the first one.
- The application brings the rules through `IRuleSource`; the library never knows where they are stored.
- **A condition must not be possible to get around**: compare the way routing does (case, trailing slash, segment
  boundary; IPv4-mapped addresses as IPv4, `ClientAddress`). Each such spelling gets a test.
- **A value that can never match, or that .NET would read as something wider, is a validation problem**, not a rule that
  silently protects nothing or too much. `RuleMatcher.Create` refuses an invalid rule.
- Rules and counters live in the process's memory. Where a shared cache could replace them: the spec, "Where a shared cache
  could go later". The counting stays behind `IRuleCounter` so that stays possible.
- **Nothing slow or fragile in a request:** the middleware reads `Snapshot<RuleSet>.Value` only. A failed load keeps the last
  rules; an invalid stored rule is logged and left out, the others apply.
- Logs name the rule and the client, never the path (the client's text), at most one line per rule, client and window.
- No regular expressions over request data.
- **Who may come in is a custom rule, how often a rate limit:** `client_ip` is offered and accepted only for custom rules, checked on
  save (`SecurityRuleChecks`), not in the library. What an admin needs to undo a rule is listed in `OwnAccess`: keep it complete.
- A new field: the enum value, its check in `RuleValidator`, its comparison in `RuleMatcher`, tests for both.
- **In TimeOps:** rules live in `security_rules`, read by `SecurityRuleSource`; a service that saves a rule reloads
  `Snapshot<RuleSet>`. A new protection of TimeOps itself is a **system rule** in `SystemSecurityRules` (the start adds its row),
  not an endpoint policy; its conditions stay in code, and a missing or damaged row falls back to the catalog.
- A test factory counts nothing (`UnlimitedRuleCounter`): tests about limits use `SecurityRuleFactory`.
- Tests carry `[Trait(TestTraits.Category, TestTraits.Security)]`.
