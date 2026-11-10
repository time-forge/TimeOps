# Profile templates and workspace profiles

Date: 2026-11-10. Status: implemented 2026-11-10 (template-not-found code is `PROFILE_TEMPLATE_NOT_FOUND`: error codes carry the feature prefix). Approved in conversation ("template sau này có thể nhiều… tách ra api trả list, api detail.
còn lại ok. làm luôn nhé"). Roadmap 5.9 part B. Part A (modules): `2026-11-10-provisioning-modules-design.md`.

## Intent

Users will write their own profiles, Ansible-style. Today the UI lists built-in profiles (metadata only) and runs them
by name. Now: built-ins become **templates** served by an API (later from a cloud catalog); a user can **Add** a
template to the workspace (their own copy, edited and managed by them) or **Apply** it directly, after editing its
YAML in the browser. Every run keeps the exact YAML it ran.

## Goals

- Template API, global (not workspace-scoped), read-only: **list** (summaries, searchable, no YAML) and **detail**
  (with YAML). Source behind a port so a cloud catalog can replace the embedded built-ins without UI changes.
- Workspace profiles in the database: create from a template (Add) or from YAML, list, get, update YAML, delete.
- Validate endpoint: parses YAML with the strict engine parser, returns errors and the parsed summary (inputs, steps).
- Runs start from YAML (template, workspace profile, or edited-but-unsaved); the run stores a YAML snapshot; the
  worker executes the snapshot.
- UI: "Run profile" on the server page opens a **Sheet**: list (templates + my profiles, search) → YAML editor
  (CodeMirror) + inputs form → Plan / Apply / Add / Save / Delete. "Apply this plan" uses the plan run's snapshot.

## Non-goals

- A Profiles page (the Sheet is the only UI). Template update notifications (a user's copy is theirs; it only records
  which template it came from). Version history of a workspace profile. Import from Git. Cloud catalog itself.
- Permissions (who may edit/run profiles): later, with RBAC. Editing YAML means running shell as root on servers —
  recorded here as the known risk until RBAC exists.
- A "destructive" flag/confirmation per profile.

## Anti-goals

- A run whose executed YAML cannot be shown afterwards.
- Invalid YAML reaching the worker (every run's YAML is parsed when the run is started).
- Breaking queued/finished runs created before this change (they have no snapshot).

## Decisions

| Topic | Decision |
|---|---|
| Template API | `GET /api/v1/profile-templates?search=` → summaries; `GET /api/v1/profile-templates/{name}` → detail with YAML (conversation) |
| Template source | Port `IProfileTemplateSource` (Application/Abstractions); `BuiltInProfileTemplateSource` (Infra) over `ProfileCatalog` + embedded YAML text (builder's call) |
| Updates | None: a workspace profile never follows its template (conversation) |
| UI | Sheet, no Profiles page (conversation) |
| Editor | CodeMirror 6: `@uiw/react-codemirror` + `@codemirror/lang-yaml` (builder's call; versions ≥ 24 h old per `minimumReleaseAge`) |
| Workspace profile name | `metadata.name` from the YAML; unique per workspace (409 `PROFILE_NAME_TAKEN`); may equal a template name (builder's call) |
| Sizes | YAML ≤ 64000 characters (profile and run snapshot) (builder's call) |
| Start a run | `StartRunRequest { yaml, inputs, checkMode, profileId?, template? }`: the YAML is what runs; `profileId`/`template` only record where it came from (builder's call) |
| Old runs | `provision_runs.profile_yaml` nullable; a queued run without it is executed from the built-in catalog by name, as today (builder's call) |
| Validation errors | `ProfileFormatException` → 400 `PROFILE_INVALID` with `details["yaml"]` = message; YAML syntax errors carry `line` (YamlDotNet mark) so the editor can mark it (builder's call) |
| Secrets | **YAML is code and holds no secrets** (repo security rules; Ansible's practice): secrets travel only as `sensitive: true` inputs, entered at run time and never stored. The parser **rejects a `default` on a sensitive input**, so stored profiles and run snapshots are safe to show verbatim. The editor shows "Do not put secrets in YAML — use a sensitive input." (builder's call after the builder check) |
| `copy` vs YAML size | A `copy` content is bounded by the 64000-character YAML; the module's 65536-byte limit stays for content built from inputs (builder's call) |
| Profile id on start | `profileId` must belong to the workspace (else 404 `PROFILE_NOT_FOUND`); `template` must exist (else 404 `PROFILE_TEMPLATE_NOT_FOUND`) (builder's call) |
| Snapshot in API | `RunDetailResponse.profileYaml` (null for old runs) (builder's call) |
| Old endpoint | `GET /api/v1/profiles` is replaced by the template API (only the dialog used it) (builder's call) |

## Design

### Engine (`TimeOps.Provisioning`)

- `ProfileCatalog` keeps the embedded YAML text per profile (`FindYaml(name)`), so templates serve the exact file.
- `ProfileParser.Parse(yaml, source)` unchanged; a `YamlException` keeps its line (`ProfileFormatException.Line`).

### Domain / DB

- `ProvisionProfile : AggregateRoot` — `WorkspaceId`, `Name` (100), `Description` (500), `Yaml` (64000), `ContentHash`
  (32), `SourceTemplate` (100, nullable), audit columns; `Update(name, description, yaml, hash, now)`.
- Table `provision_profiles`: alternate key `(workspace_id, id)`, unique `(workspace_id, name)`, FK workspace cascade.
- `provision_runs`: add `profile_yaml` (64000, nullable), `profile_id` (uuid, nullable, no FK — history survives
  deletion), `source_template` (100, nullable).
- Migrations for SQLite and Postgres (`AddProfiles`); `docs/database.md` updated.
- `IProfileRepository : IRepository<ProvisionProfile>`: `FindAsync(ws, id)`, `ListAsync(ws)`, `NameExistsAsync(ws, name, exceptId)`.

### Application / Infra

- `IProfileTemplateService`: `ListAsync(search)`, `GetAsync(name)` (404 `PROFILE_TEMPLATE_NOT_FOUND`).
- `IProfileService` (workspace): `ListAsync`, `GetAsync`, `CreateAsync(CreateProfileRequest { yaml, sourceTemplate? })`,
  `UpdateAsync(id, UpdateProfileRequest { yaml })`, `DeleteAsync`, `Validate(ValidateProfileRequest { yaml })`.
- `IRunService.StartAsync` parses `request.Yaml`; stores snapshot + source; worker parses the snapshot.
- Errors: `PROFILE_NOT_FOUND` 404, `PROFILE_NAME_TAKEN` 409, `PROFILE_INVALID` 400, `PROFILE_TEMPLATE_NOT_FOUND` 404.

### Api

- `ProfileTemplateEndpoints` (`/profile-templates`), `ProfileEndpoints` (`/workspaces/{ws}/profiles`, plus
  `POST /workspaces/{ws}/profiles/validate`). OpenAPI → `pnpm gen:api`.

### Frontend

- `components/runs/run-profile-sheet.tsx` replaces `provision-dialog.tsx`: left: search + "Templates" + "My profiles";
  right: CodeMirror YAML editor (debounced validate, errors listed, syntax line marked), inputs form from the
  validation summary, buttons **Plan** (primary), **Apply now**, **Add to workspace** (template, or edited YAML),
  **Save** (workspace profile, when changed), **Delete** (workspace profile, confirm).
- Run page: "View YAML" (snapshot); "Apply this plan" starts with the snapshot YAML, or opens the Sheet prefilled when
  the plan had sensitive inputs.

### Tests

Integration: template list/search/detail/404; workspace profile CRUD, name conflict, invalid YAML (400 with details),
cross-workspace isolation; validate (ok + syntax error with line); run from inline YAML stores the snapshot and runs
it; run from edited YAML runs the edited steps; old-run fallback (no snapshot) still executes.

### Docs

`docs/api/profiles.md` (new), `docs/api/runs.md`, `docs/database.md`, `docs/provisioning.md`, `docs/ui.md`,
`docs/roadmap.md` 5.9.
