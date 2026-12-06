# Encrypt application sources at rest

Date: 2026-11-11. Status: **agreed in conversation** (user: "làm mã hóa trước đi. keyvault làm trong lần sau. lưu ý test nhé").
Builds on `2026-11-10-kubernetes-deploy-design.md` (applications, runs).

## Why

An application's YAML and Helm values are stored in plaintext (`applications.yaml`, `applications.values_yaml`) and
copied onto every run (`app_runs.yaml`, `app_runs.values_yaml`). Users may put `kind: Secret` data in the YAML or
passwords in chart values (`auth.rootPassword`), and TimeOps keeps allowing that (as GitOps and
container-management tools do). The database is TimeOps' "Git": column dumps, logs and partial exports must not expose those values. (A full copy
still does while the key ring lives in the same database: known limitation in `docs/database.md`.)

## Decisions

| Topic | Decision |
|---|---|
| What | `yaml` and `values_yaml` of applications **and** of the run snapshots are stored only as ciphertext through `ISecretProtector` |
| Scope | Workspace id + purpose `app-yaml` / `app-values` (two purposes: a value copied to the other column does not decrypt) |
| Where | Encrypt in the services on create/update; runs copy the application's ciphertext as is (same workspace, same purpose); decrypt in memory only when building a response or rendering a run. Rendered manifests are never stored (unchanged) |
| API | `AppResponse.yaml` / `valuesYaml` and the run snapshot still return the text (the editor needs it); both gain `sourceUnreadable` (see Failure) |
| Columns | Renamed to `yaml_ciphertext` / `values_ciphertext` (both tables), length 90000 (ciphertext of the largest allowed text) |
| Limits | YAML and values ≤ **64000 UTF-8 bytes** (was 64000 characters: multibyte text could overflow the ciphertext column on Postgres). Text that is not valid UTF-16 (lone surrogates) is a 400. The kubeconfig limit becomes 32000 UTF-8 bytes for the same reason |
| Existing rows | **Not converted** (decided after review, user: "app mình chưa chạy, đang dev thôi"): applications were never released, so only development databases hold rows written before; they show as `sourceUnreadable` until pasted again. The migration only renames the columns. (A startup backfill was built and removed: it scanned every run on each start for a one-time conversion nobody needs.) |
| Failure | A value that does not decrypt (lost key ring) never shows ciphertext as YAML. (Changed after review: a 500 left the application unreachable in the UI.) GET returns the application with `yaml`/`valuesYaml` null and `sourceUnreadable: true`, so it can be pasted again, uninstalled or deleted; the run detail flags its snapshot the same way; a run fails with a fixed message |
| Format | Byte-exact round trip: no trimming, no newline or encoding normalization |

## Not in this step

Key Vault / External Secrets Operator guide or a TimeOps secret store (next step), a "contains Secret data" badge,
Git sources, moving the Data Protection key ring out of the database (known limitation in `docs/database.md`).
