# Audit log

**Observe → Audit log** shows who changed what in the workspace, and when. It never shows a secret value.

## What is recorded

| Area | Recorded actions |
|---|---|
| Cluster resources | Edit YAML, delete, restart, scale, open a pod shell, **reveal** or edit a Secret |
| Secrets and variables | Create, change, delete secrets, variables and their groups |
| Credentials | Create, change (which fields), delete, and **use**: every time a saved credential is sent to a host or URL by a test |
| Servers, repositories, pipelines, environments | Create, change, delete (environments: reorder too) |

Reading lists and pages is not recorded; only changes, Secret reveals and credential uses are.

## Read the list

| Column | Meaning |
|---|---|
| **When** | How long ago (hover for the exact time) |
| **Actor** | The user, or `System` for work TimeOps did by itself (for example the upgrade that moved repository tokens into credentials, or a password reset run on the host: `user.password_reset`, see [Reset a password](reset-password.md)) |
| **Action** | What happened (`credential.update`), its area below. A **secret** badge marks actions that revealed or sent a secret |
| **Object** | The kind and name of what changed, and its cluster for Kubernetes objects |
| **Details** | A short summary, for example `changed: secret` or `destination: https://github.com/org/repo` |

Click a row for everything recorded: the outcome, the object's stable key (it stays the same if the object is deleted
and recreated), the details and a **trace id** your administrator can match with the server logs.

## Filter

- **Time range**: last 24 hours, 7 days (default), 30 days or 90 days.
- **Category**, **Cluster**.
- **Search**: part of the actor, the action or the object's name. It is **case-sensitive** (`Prod` does not find
  `prod`).

The newest events come first. **Load more** at the bottom shows older ones within the range.
