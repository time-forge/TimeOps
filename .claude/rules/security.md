---
paths:
  - "backend/Core/TimeOps.Security/**"
  - "backend/Core/TimeOps.Security.AspNetCore/**"
  - "backend/Tests/TimeOps.Security.Tests/**"
---

# Security library rules

Design: `docs/superpowers/specs/2026-12-17-security-rules-design.md`; plan: `docs/security.md` (SEC-40, SEC-45, SEC-42).

- **What belongs here:** what protects incoming requests and outgoing connections, knows no database and nothing of
  TimeOps. **What does not:** secrets and the master key, sign-in, roles and permissions, SSH, anything stored.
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
- A new field: the enum value, its check in `RuleValidator`, its comparison in `RuleMatcher`, tests for both.
- Tests carry `[Trait(TestTraits.Category, TestTraits.Security)]`.
