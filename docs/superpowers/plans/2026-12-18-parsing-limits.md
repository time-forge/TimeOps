# Parsing limits (SEC-57): plan

Spec: `docs/superpowers/specs/2026-12-18-parsing-limits-design.md`. Tests first; every test carries the security trait.
A stack overflow kills the test host: write the deep tests at a depth just over the limit and well under the crash
(e.g. 150 levels) for the guard, and one Api test at 6 000 levels that only passes once the guard is in place.

1. **Engine tests, `YamlLimits`** (`Tests/TimeOps.Kubernetes.Tests/YamlLimitsTests.cs`): 100 levels load, 101 refused
   with a line; flow and block nesting; a 7-level alias bomb refused fast; ordinary anchors and `<<` merges load; a
   refusal is a `YamlException`. Then `YamlLimits`.
2. **Engine tests of the users**: `ManifestParser.Parse`, `SecretPlaceholders.ScanValues` / `SubstituteValues`,
   `HelmValues.Validate` refuse a deep document and an alias bomb with their own exception or message. Switch the
   sites to `YamlLimits.Load`.
3. **Application sites**: `DockerValidators` (compose), `ComposeOrder`, `DockerDomainMappings`,
   `DockerTemplateRenderer`, `DockerTemplate`; Infra `GitSourceLayout`. Tests for compose validation (deep, bomb).
4. **Convention test**: no `new YamlStream(` in `Src/` outside `YamlLimits`.
5. **Profiles**: `ProfileParserTests`: module arguments 150 levels deep → `ProfileFormatException`; then
   `WithMaximumRecursion`.
6. **Helm output**: `HelmTemplateRendererTests` with the fake helm script printing more than the limit (the limit
   injectable for the test) → render fails with the message, helm stopped. Then the bounded reader in `HelmCli`.
7. **Api tests** (`SecurityTest/Injection/ParsingLimitsTests.cs`): create an application with 6 000-level YAML → 400
   `Yaml`; an alias bomb → 400 quickly; Docker compose and Helm values the same; a profile with deep module
   arguments → 400; a 2 MiB JSON body to a write endpoint → 413; a JSON body 100 levels deep → 400. Then the Kestrel
   limit (`Program.cs` / a config extension).
8. Break each check on purpose, verify-change (SQLite + Postgres), convention-reviewer, adversarial reviewer,
   `docs/security.md`, `.claude/rules/secure-coding.md` "Parsing and limits" (YAML only through `YamlLimits.Load`).
