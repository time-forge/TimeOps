# Docker applications from templates (form)

Status: built (2026-12-04), PostgreSQL first. Follows the Docker target (phase 1) and Docker secrets (phase 2a)
specs of 2026-12-04.

## Goal

Next to "paste a compose file", create a Docker application from a **template**: pick PostgreSQL, fill a form (version,
user, database, port), TimeOps generates the compose file, the password becomes a workspace secret. The application
stays tied to its template: it is edited with the same form.

Studied before deciding (2026-12-04): a PaaS with one table and one hand-written form per database type, tango-cloud
(`resource_templates.json`: presets that only pre-fill a generic image / env form), time-cms-ui (forms rendered from
field definitions).

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Template file | YAML embedded in the code (`TimeOps.Application/Features/Docker/Templates/*.yaml`), strict parsing at startup (a broken built-in template stops the start, like built-in profiles) | Data, not code; adding a template is adding a file; YAML because most of it is a compose file |
| Inputs | Declared in the template: `name`, `label`, `type` (`text` \| `number` \| `select` \| `secret`), `description`, `default`, `required`, `pattern` / `min` / `max` / `options`, `generate` (secret length); a secret's `pattern` checks typed values only (2026-12-05, MySQL); `options` on a `text` are suggestions, each one checked like a value, and any value matching `pattern` is accepted (2026-12-08: the databases' `version` takes any image tag, `latest` included, at the user's risk; the form warns on `latest`) | The form is rendered from them (one UI for every template); the Api validates with the same rules |
| Rendering | `{{ inputs.NAME }}` inside string values of the template's compose YAML (parsed, never raw text); an entry (mapping key or list item) whose value references an **empty optional** input is dropped, and a list or mapping left empty goes too | Values can never change the document's structure; optional parts (a published port) without a template language |
| Secret inputs | One text field; the value decides (revised 2026-12-04). Exactly `${{ secrets.NAME }}` (the whole value, any spacing) = that **workspace secret**, resolved per run from the attached groups. Anything else = a value **stored encrypted on the application** (`template_values_ciphertext`, purpose `docker-template-values`), rendered as `${TIMEOPS_INPUT_<INPUT>}` and written to the env file by each run. Empty on create = generated (letters and digits, `generate` long); empty on edit = kept; a value containing any other `${{` is refused (a typo never becomes the password). Stored values are revealed / copied through an audited endpoint | Most users want the password to belong to the app (as in other self-hosted PaaS tools), and deleting the app removes it; creating `<APP>_<INPUT>` workspace secrets left orphans and name clashes. Sharing and versions stay available through a reference. Workspace secrets have no reveal, the app's own values do |
| Storage | `docker_applications`: `template` (nullable; null = a pasted compose file), `template_version`, `inputs_json` (non-secret values), `template_secrets_json` (secret input → referenced workspace secret name), `template_values_ciphertext` (the other secret inputs, encrypted; copied to each run). The rendered compose file is stored in `compose_ciphertext` at every save | Runs, plan, apply, secrets and the host side do not change: they run the stored compose file |
| Edit | Template applications are edited with the template's form (PUT with `inputs`); a `compose` in the request is refused for them, and `inputs` for compose applications | Form and compose file can never disagree |
| Template versions | `template_version` records the version used at the last save; saving re-renders with the current template | A template fix reaches an application at its next save and apply, never silently |
| Delete | Stored values go with the application; referenced workspace secrets stay | A workspace secret may be used by something else |
| Provisioning inputs | Separate model for now; unifying the input types of profiles and templates is a later refactor | Avoids touching the provisioning engine and its YAML |

## PostgreSQL template (first)

Inputs: `version` (text with suggestions `18-alpine`, `17-alpine`, `16-alpine`, any image tag accepted), `user` (text, default `postgres`), `database`
(text, default `app`), `password` (secret, generated, 32), `port` (number, optional: publishes the server port to
5432). Compose: `postgres:<version>`, `POSTGRES_USER` / `POSTGRES_DB` / `POSTGRES_PASSWORD`, a named volume for
`/var/lib/postgresql` (the parent of the data directory: works for 16 and 17 and for 18, whose image moved `PGDATA`
below `/var/lib/postgresql/18`), healthcheck `pg_isready`, `restart: unless-stopped`, `logging` limited to 10 MB × 3.

## Api

- `GET /workspaces/{ws}/docker-templates`: name, title, description, version, inputs.
- `POST /docker-apps`: `{ dockerHostId, name, template, inputs, secretInputs?, timeoutSeconds?, secretGroupIds? }`
  (`compose` omitted). `inputs`: name → value (strings); `secretInputs`: name → value (empty or missing = generated).
- `PUT /docker-apps/{id}`: `{ inputs, secretInputs?, timeoutSeconds?, secretGroupIds? }` for template applications.
- The application response carries `template`, `templateVersion`, `inputs` (non-secret values) and the secret names.
- `POST /docker-apps/{id}/template-values/{input}/reveal`: a stored secret input's value, audited first.
- Errors: `DOCKER_APP_TEMPLATE_UNKNOWN`, `DOCKER_APP_TEMPLATE_INPUT_INVALID` (details per input),
  `DOCKER_APP_TEMPLATE_MISMATCH` (compose sent for a template application, or inputs for a compose application),
  `DOCKER_APP_TEMPLATE_VALUE_NOT_FOUND` / `DOCKER_APP_TEMPLATE_VALUES_UNREADABLE` (reveal).

## UI

New Docker app (layout since 2026-12-05, `docs/ui.md`): **From a template** | **Compose file** source cards; a
template is picked from a select, then the form rendered from the
inputs. A secret field is masked while it holds a value and plain text while it holds a reference; **Insert secret**
writes `${{ secrets.NAME }}` from the app's groups. Template applications show the form on the app's Configuration tab (a referenced
input shows its reference, a stored one is empty = keep, with show / copy buttons that call the reveal endpoint) and
the generated compose file read-only.

## Later

More templates (MySQL / MariaDB, Redis, MongoDB, MinIO, n8n…), "detach from template" (keep the compose file, drop the
form), backups.

## Connection and ports (2026-12-05)

- `compose ps` `Publishers` are parsed into each container's `ports` (stored in `containers_json`, no schema change).
- `metadata.category` / `metadata.icon` (optional) are picker hints. A category is one of `database`, `application`, `system`
  (2026-12-08, `TemplateCategories`: by what the app is for, so Redis is a `database`, not a `cache`; another value is
  refused). How many services a template runs is not a category (a "N services" hint later, if needed).
- `spec.connection` (optional, strict): `scheme`, `service` (a service of the template's compose file), `port`
  (1–65535), `user` / `database` (names of non-secret inputs), `password` (name of a secret input), `url` (pattern with
  `{user}`, `{password}`, `{host}`, `{port}`, `{database}` only). Adding it does not change the compose file, so the
  template version stays.
- The response's `connection` is computed on every read from the template, the inputs and the last container state;
  it names the password's source (stored input or workspace secret), never the value. The client asks the reveal
  endpoint for a stored value.
