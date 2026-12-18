# Profiles API: templates and workspace profiles

Design: `docs/superpowers/specs/2026-11-10-profile-templates-design.md`. Profile format and modules:
`docs/provisioning.md`. Every route needs a session.

**YAML is code and holds no secrets.** Secrets are `sensitive: true` inputs, entered when running and never stored; a
`default` on a sensitive input is rejected (`PROFILE_INVALID`). Stored profiles and run snapshots are shown verbatim.

## Templates (global, read-only)

The built-in profiles today; a cloud catalog later (same API).

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/v1/profile-templates?search=` | `ProfileSummaryResponse[]` (name, description, supportedOs/Arch, stepCount), ordered by name; `search` matches name or description, case-insensitive | |
| GET | `/api/v1/profile-templates/{name}` | `ProfileTemplateResponse` (summary fields + `inputs`, `steps`, `yaml`) | 404 `PROFILE_TEMPLATE_NOT_FOUND` |

## Workspace profiles

A workspace's own copies (usually **Add**ed from a template). They never follow later template changes. The name is
the YAML's `metadata.name`, unique per workspace. Limits: name ≤ 100 and description ≤ 500 characters (else
`PROFILE_INVALID`); name, description and step names without control, invisible or text-direction characters (else
`PROFILE_INVALID`, also from `validate` and when a run starts), YAML ≤ 64000 characters. A stored profile that a newer TimeOps no longer accepts is still listed
and opened, with `parseError` set, so it can be fixed in the editor.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/profiles` | `WorkspaceProfileResponse[]` ordered by name | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/profiles/{id}` | `WorkspaceProfileDetailResponse { profile, inputs, steps, yaml }` | 404 `PROFILE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/profiles` | `CreateProfileRequest { yaml, sourceTemplate? }` → detail | 400 `VALIDATION_FAILED` (empty, > 64000 chars), 400 `PROFILE_INVALID` (`details["yaml"]`), 404 `WORKSPACE_NOT_FOUND`, 409 `PROFILE_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/profiles/{id}` | `UpdateProfileRequest { yaml }` → detail (name follows `metadata.name`) | 400 `VALIDATION_FAILED`, 400 `PROFILE_INVALID`, 404 `PROFILE_NOT_FOUND`, 409 `PROFILE_NAME_TAKEN` |
| DELETE | `/api/v1/workspaces/{ws}/profiles/{id}` | 204 (runs keep their YAML snapshot) | 404 `PROFILE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/profiles/validate` | `ValidateProfileRequest { yaml }` → `ProfileValidationResponse { valid, error, line, name, inputs, steps }`; never an error status | |

`line` is set for YAML syntax errors (the editor marks it); semantic errors name the path instead
(`profile.yaml: spec.steps[2].module.ufw.port …`).

## Running

`POST /api/v1/workspaces/{ws}/servers/{serverId}/runs` takes the YAML itself (see `docs/api/runs.md`): a template's,
a workspace profile's, or edited and not saved. The run stores that YAML (`RunDetailResponse.profileYaml`).
