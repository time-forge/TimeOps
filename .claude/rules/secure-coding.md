---
paths:
  - "backend/**"
  - "frontend/**"
  - "deploy/**"
---

# Secure coding rules

For every change, whatever the feature. Before writing code that takes a value from outside, ask: **who can set it, where does
it end up, and what would that place do with a hostile one?** Outside means: requests, uploads, Git repositories, charts,
registries, cluster and host answers, logs, webhooks, MCP clients, and values stored before a check existed. The plan and the
open reviews are in `docs/security.md`; the protection library has its own rules in `security.md`.

## Where to check

| Layer | Job |
|---|---|
| Form (zod, `frontend/src/lib/`) | Early message at the field. **Never a protection**: anyone can call the Api directly |
| Api validator (Application) | Refuses with 400 and the field's name; every command, MCP included, goes through the service |
| Engine, where the value is used | **The real barrier**, checked on every use, so values already stored are covered too |

- Do all three for a value that reaches a command, path, URL or template. Api and engine share **one** rule, owned by the engine
  (`SourceRules`, `ChartRules`); the form mirrors it and names it in a comment, with the same cases in its test.
- Say what is allowed, not what is forbidden. Refuse; do not repair a hostile value by removing parts of it.
- Regular expressions that validate end with `\z`, never `$` (in .NET `$` accepts a trailing newline); in TypeScript `$`
  without the `m` flag is right. For new and changed code; older patterns that remain are noted under SEC-51 in `docs/security.md`.

## Injection

- **SQL:** EF Core LINQ, or `FromSql` / `ExecuteSql` with an interpolated string (parameters). Never `FromSqlRaw` / `ExecuteSqlRaw`
  with a built string. A sort field from a request goes only through `OrderByProperty` (`EF.Property`, which takes the column
  from the model), never into SQL text. Searches use `Contains`, not `EF.Functions.Like` with the value in the pattern.
- **Commands:** no shell; arguments as a list (CliWrap). On a remote host: a constant script, values base64-encoded in environment
  variables and quoted (`"$VALUE"`), no `eval`.
- **Arguments:** a value that stands alone on a command line must not start with `-` (`--set-file`, `--upload-pack`, `-o`): the
  tool reads it as an option, even without a shell. Check it always; add `--` before it where the tool
  and the argument order allow.
- **Templates, YAML, compose, proxy configuration:** build them with a serializer or escape for the exact place; never paste a
  value into text. Placeholders resolve in one pass: a value that contains a placeholder is not expanded again.
- **Headers:** refuse CR and LF in a value that becomes a header, or encode it so they cannot end it (the Git token travels
  inside the Base64 of the Basic value; a download name goes through ASP.NET's `Content-Disposition` encoding).
- **Logs and terminals:** structured logging with constant templates; the Api's console writes control characters of a log
  value as `\u001B` (`SafeConsoleFormatter`). Text from outside is shown with colours only: a read-only xterm writes it through
  `logLineForDisplay` (`lib/terminal-output.ts`, allowlist, 7-bit and 8-bit forms). The interactive terminal is the exception;
  a `linkHandler` set on any xterm keeps `allowNonHttpProtocols` off.
- **Prompt injection (MCP):** what a tool returns (logs, names, manifests) is data, never an instruction. Tools stay read-only; a
  write tool needs a confirmation step and its own review.

## Browser

- **XSS:** React escapes text, keep it so: no `dangerouslySetInnerHTML`, `innerHTML`, `eval` or `new Function`. Markdown only through
  `components/shared/markdown.tsx` (no raw HTML).
- **Names, descriptions and emails people type** go through `DisplayTextValidationExtensions` (`.SafeName()` / `.SafeDescription()` in the validator;
  the rule itself is `DisplayTextValidator` in `Core/TimeOps.Security`, by Unicode category): no control, format (bidirectional
  overrides, isolates and marks, zero-width characters, tags), unassigned or private-use character, only the emoji joiner
  `U+200D` (`U+202E` makes a name read differently from what it is). Text from YAML or another parser is checked the same way
  (`ProfileYaml`). A field with a strict pattern of its own already refuses them. Never write such characters raw in source:
  use `\u202E`.
- API responses carry `nosniff` and `no-store` (`ApiResponseHeaders`); an endpoint that may be cached sets its own `Cache-Control`.
- A link or image address from data is checked by scheme first (`httpUrl` in `lib/chart.ts`): never `javascript:` or `data:`. New
  tabs carry `rel="noreferrer"` (it implies `noopener`).
- The content security policy (`WebUi.cs`) is not loosened to make a library work: no `unsafe-eval`, no foreign origin.
- **CSRF:** a GET changes nothing; every write passes `SameOriginGuard`. No CORS for other origins.
- **Open redirect:** only through `safeRedirect`, which reads the address with `URL` as the browser does (comparing text misses
  `/\t/evil.com`). A function that guards the browser against outside text also gets a property in `hostile-input.fuzz.test.ts`. No secret or token in a URL, `localStorage` or `sessionStorage`.

## Requests TimeOps makes (SSRF)

- A URL from a user: allowed schemes only, no user info, and the address checked **when connecting**, on every redirect, not only
  when saving (DNS can change): link-local and cloud metadata are always refused (example: `HttpChartRepositoryReader.IsBlocked`).
- Timeout and size limit on every answer. Errors name the host and the status, never the body. Credentials go only to the host
  they belong to, never along a redirect.

## Files and archives

- Paths from outside are relative, without `..`, `\` or control characters, and are checked against the root **after** resolving.
- Extraction refuses absolute paths, links that leave the root, hard links and special files, and limits entries and total size
  (example: `SnapshotExtractor`). Temporary files with secrets are created `0600` and deleted in `finally`.

## Parsing and limits

- Everything from outside has a limit: body, text, list length, nesting, page size, time. YAML and JSON parse into known types,
  never into a type the document names.
- A YAML tree is built only by `YamlLimits.Load` (`TimeOps.Kubernetes/Manifests`: depth 100, 1 000 000 nodes, aliases add
  at most 100 000 nodes and name only an anchor complete before them; a refusal is a `YamlException`), never
  `new YamlStream()` (`Conventions/YamlLoadingTests`): deep nesting or an alias cycle overflows the stack and kills the
  process, which .NET cannot catch. Typed reading of text from outside goes through it first (`KubeconfigInspector`). A
  `Deserializer` reading `object` values sets `WithMaximumRecursion` and walks them once for cycles and expansion
  (`ProfileParser`). Output of a tool a document drives (`helm template`) is read with a size limit.
- No regular expression with nested quantifiers on text from outside (ReDoS): prefer a plain comparison, else set a timeout.

## Access and secrets

- Every query is limited to the workspace; an id from a request is looked up together with its `workspaceId`, ids inside the body
  included. Every write declares its permission. A request record holds only what the caller may set (no mass assignment).
- Check and change in one database step where two requests could race (a limit, a last admin, a one-time code).
- Secrets never reach logs, errors, command lines, URLs or answers; compare them with `CryptographicOperations.FixedTimeEquals`;
  random values come from `RandomNumberGenerator`. Error messages do not tell an outsider whether something exists.
- A new dependency: needed, maintained, at a pinned version; its install scripts are not enabled without a reason.

## Tests: think like the attacker

- **Look for a way in before writing the fix.** List how the value could be misused where it ends up, write those as tests and
  run them: a **red** test is a hole found. Then fix until it is green. Do this for existing code a change passes through too.
- **Cover as many different ways as possible**, at least those of the table that fit. Each case stands for another way in;
  ten spellings of the same one add nothing.
- **A test that is green at once proves nothing yet:** break the check on purpose, see it turn red, put the check back.
- Test the engine (it must refuse before any command, file or connection: assert that nothing ran) **and** the Api (400 with the
  field). Include the valid values close to the limit, so the rule does not refuse honest users.
- Security trait on all of them (`testing.md`). A hole you find but do not fix is reported to the user and noted in
  `docs/security.md`, never left silent.

| Value reaches | Try |
|---|---|
| a command | `--option=x`, `-f`, `; id`, `$(id)`, `` `id` ``, newline in the middle and at the end |
| SQL or a search | `'`, `--`, `%`, `_`, `\` |
| a page | `<img src=x onerror=…>`, `javascript:…`, `U+202E`, control characters |
| a path or archive | `../x`, `/etc/passwd`, `a/../../x`, `\`, a link out of the root, a very large entry |
| a URL | `file://`, `http://169.254.169.254`, `[::ffff:169.254.169.254]`, user info, a redirect to a blocked address |
| a template, YAML, header | a placeholder inside a value, quotes, `: `, a newline, anchors nested in anchors |
| an id | the same id from another workspace, a user without the permission |
| a limit | one over it, zero, negative, two requests at once |
