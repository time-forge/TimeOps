# SEC-54 Cross-site scripting: display text and API response headers

Item: `docs/security.md` SEC-54. Audit 2026-12-18, attack tests in
`backend/Tests/TimeOps.IntegrationTests/FeatureTests/SecurityTest/Injection/XssTests.cs`,
`frontend/src/components/shared/markdown.test.tsx`, `frontend/src/lib/chart.test.ts`.

## What the audit found

Checked and safe (tests green, and red when the check is switched off):

- **No raw HTML sink** in `frontend/src`: no `dangerouslySetInnerHTML`, `innerHTML`, `insertAdjacentHTML`, `eval`,
  `new Function`, `iframe` / `srcDoc`. React escapes every value it renders.
- **Markdown** (`components/shared/markdown.tsx`, chart READMEs): `react-markdown` without `rehype-raw`, so raw HTML
  (`<script>`, `<img onerror>`, `<svg onload>`, `<iframe>`) renders no element; links only `http(s)`, images only `https`.
- **Dynamic `href` / `src`**: chart links through `httpUrl`, chart icons through `chartIconUrl` (https only), domain links
  built with a fixed `http://` / `https://` prefix around an Api-validated host name, template logos from a fixed path.
- **Markup in a name** (`<img src=x onerror=…>`) is stored and returned as text in `application/json`.
- **Server file download**: always `application/octet-stream` as an attachment, so a server's HTML or SVG never renders on
  TimeOps' origin. The UI itself has a strict CSP, `nosniff` and `no-referrer` (`WebUi.cs`).

Holes:

1. **Names and descriptions take control and bidirectional characters.** Every free-text name and description accepts
   `U+202E` (right-to-left override), the other overrides, embeddings and isolates, C0 controls (NUL, ESC, newline), DEL
   and C1 controls.
   - *How it is used:* a member names a credential `invoice\u202Efdp.exe` or a server `prod\u202E…`; the UI shows a name
     that reads differently from what it is (a server that looks like another one in a list, a picker, an audit entry).
     ESC sequences reach logs and terminals that show names. On Postgres a NUL makes the request fail with 500 (Postgres
     refuses byte 0); on SQLite it is stored.
   - *Proof:* `XssTests.CreateServer_NameWithControlOrBidiCharacter_IsRefused`,
     `CreateCredential_NameOrDescriptionWithControlOrBidiCharacter_IsRefused`,
     `CreateWorkspace_NameOrDescriptionWithControlOrBidiCharacter_IsRefused` (27 cases red, the NUL case a 500 on
     Postgres).
2. **API responses have neither `X-Content-Type-Options: nosniff` nor `Cache-Control: no-store`.**
   - *How it is used:* without `nosniff` a browser may sniff a response as another type; without `no-store` responses
     holding names, audit entries or revealed values may stay in the browser's disk cache on a shared machine after
     sign-out.
   - *Proof:* `XssTests.ApiResponses_AreNeverSniffedNorCached`.

## The fix

### 1. One display-text rule (Core library, by code point)

`Core/TimeOps.Security/Input/DisplayTextValidator.cs` holds the rule, so the protection library's own rule names follow it too;
`TimeOps.Application/Common/DisplayTextValidationExtensions.cs` gives it to the validators. It walks the text **by code point** (`Rune`) and
says what is allowed rather than listing what is forbidden:

- Refused: every character of the Unicode categories control (`Cc`: C0 including tab and newline, DEL, C1), format
  (`Cf`: bidirectional embeddings, overrides, isolates and marks `U+200E` / `U+200F` / `U+061C`, zero-width space and
  word joiner, BOM `U+FEFF`, soft hyphen, tag characters `U+E0000–U+E007F`), line and paragraph separators (`Zl`, `Zp`),
  unassigned (`Cn`), private use (`Co`) and any lone surrogate.
- `IsSafeDescription` also keeps `\n`, `\r` and `\t` (a description may have several lines).
- Kept on purpose: every letter and mark of every script (Vietnamese, Arabic and Hebrew read right to left by themselves,
  without a control character), emoji with skin tones and variation selectors (`Mn`), and `U+200D` (zero-width joiner,
  which joins emoji: the one format character allowed).
- FluentValidation extensions `SafeName()` / `SafeDescription()` with one message each ("must not contain control,
  invisible or text-direction characters"), added to every free-text field:

| Request | Fields |
|---|---|
| workspaces create / update | `name`, `description` |
| servers create / update | `name` |
| clusters create / import | `name` |
| credentials create / update | `name`, `description` |
| workspace secrets create / update | `description` |
| secret groups create / update | `description` (`name` already has a strict pattern) |
| source repositories create / update | `description` (`name` already has a strict pattern) |
| Docker hosts create | `name` |
| access tokens create | `name` |
| environments create / update | `name`, `description` |
| users create, first-run setup | `email` (a format check alone accepts these characters around the `@`) |
| security rules (`RuleValidator`, Core) | `name` (before: control characters only) |
| provisioning profiles (`ProfileYaml`: create, update, validate, run) | `metadata.name`, `metadata.description`, every step's `name` (a YAML double-quoted scalar can hold `\u202E` or `\0`) |

Fields with a strict pattern already (DNS labels, slugs, role names, group and repository names, Docker objects, file
names) are not touched: their pattern refuses these characters.

**Which mechanism stops which attack:** the Api validator stops a lying name or an escape sequence from being stored
(every command, MCP included, goes through the service and its validator). There is no engine here: the value only
reaches the browser, where React escapes markup.

### 2. API response headers (Api)

A small middleware in `TimeOps.Api` (`ApiResponseHeaders`) on `/api`, `/hubs` (negotiate), `/openapi` and `/mcp`: every response gets `X-Content-Type-Options: nosniff`
and, unless the endpoint set its own, `Cache-Control: no-store`. Registered before the endpoints, so errors, 401 / 404
envelopes and file downloads get them too.

## Review findings (fixed in the same change)

A fresh reviewer, asked to find another way past the first fix, found five; each has a test that was red first:

1. A blocklist of `Cc` and the bidi controls left other invisible characters (`U+200B`, `U+2060`, `U+FEFF`, `U+200F`,
   tag characters, unassigned and private use code points, lone surrogates): the rule became the category check above.
2. Provisioning profile names, descriptions and step names come from YAML, not a validator:
   `XssTests.Profile_TextWithControlOrInvisibleCharacter_IsRefused`.
3. Security rule names only refused control characters: `RuleValidatorTests.Validate_NameWithBidiOrInvisibleCharacter_IsRefused`.
4. User emails passed the format check with `\u202E` or NUL: `UserTests.Create_EmailWithControlOrInvisibleCharacter_IsRefused`,
   `SetupTests.Complete_EmailWithTextDirectionCharacter_ReturnsValidation`.
5. Hub negotiation and MCP answers missed the headers: two cases in `XssTests.ApiResponses_AreNeverSniffedNorCached`.

## Behaviour that changes

- Creating or renaming with one of these characters answers 400 `VALIDATION_FAILED` with the field (a profile: 400
  `PROFILE_INVALID`; a security rule: its field problem). A tab in a name is refused too (it was accepted).
- Values stored before stay as they are and are shown as before; saving such a record again asks to fix the field.
- The browser no longer caches API responses (the UI already refetches them through TanStack Query).

## Out of scope

- **Cleaning values already stored:** no migration rewrites user data; an edit asks for a fix. A display-side
  `unicode-bidi: isolate` for old values can come later if one shows up.
- **Form mirror in the frontend:** the Api's field error is mapped onto the field already; names reach no command, path
  or URL, so `secure-coding.md` does not ask for the third layer.
- **Free text in other places** (run logs, Kubernetes object names, container output): remote text, shown in xterm
  sanitized to colours, or escaped by React; not names a member types.
