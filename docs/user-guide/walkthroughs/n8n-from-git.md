# Walkthrough: n8n from a private GitHub repository

From creating a GitHub token to a tested connection, then (next release) deploying the n8n chart that lives in the
repository.

> **Example values.** This page uses the repository `https://github.com/your-account/my-gitops.git` (private)
> and its chart in `apps/n8n`. Replace the URL, names and paths with your own.

| Step | Status |
|---|---|
| 1. Create a read-only GitHub token | available |
| 2. Connect the repository in TimeOps | available |
| 3. Test the connection | available |
| 4. The chart and its database (CloudNativePG) | available |
| 5. Deploy n8n from Git | available |

## 1. Create a read-only GitHub token

The repository is private: without a token, GitHub answers "not found" to anyone else (TimeOps shows *Authentication
failed*). Your own `git clone` may work without a token because macOS keeps your GitHub login in the Keychain;
TimeOps never uses that login.

Use a **fine-grained personal access token** limited to this one repository:

1. GitHub → your avatar → **Settings** → **Developer settings** → **Personal access tokens** → **Fine-grained tokens**
   → **Generate new token**.
2. **Token name**: `timeops-my-gitops`. **Expiration**: 90 days (or your policy; note the date: TimeOps tests
   fail with *Authentication failed* after it).
3. **Resource owner**: the account or organization that owns the repository (`your-account`). For an organization,
   its admins may have to approve the token.
4. **Repository access** → **Only select repositories** → `my-gitops`.
5. **Permissions** → **Repository permissions** → **Contents: Read-only**. (**Metadata: Read-only** is added
   automatically.) Nothing else: TimeOps never writes to the repository.
6. **Generate token** and copy it (`github_pat_…`). GitHub shows it only once.

A personal token stops working when its owner leaves or loses access. For a team, a GitHub App (planned) or a
machine account is more durable.

## 2. Connect the repository

1. In TimeOps open **Delivery → Repositories** → **Connect repository**.
2. Fill in:

   | Field | Value |
   |---|---|
   | Name | `my-gitops` (cannot be changed later) |
   | URL | `https://github.com/your-account/my-gitops.git` |
   | Description | `n8n, nocodb, keycloak charts` |
   | Credential | click **New** → Name `github-gitops`, Kind **Token**, Username empty (GitHub's default `x-access-token` is used), Token = the `github_pat_…` token → **Create** |

   The new credential is selected in the picker. It is also listed under **Infrastructure → Credentials**, where you
   rotate the token later.
3. Do not click **Connect** yet: test first.

## 3. Test the connection

Click **Test connection** in the dialog. TimeOps asks GitHub for the default branch with the token and shows:

- **Connected. main is at 0ca9be3.** → click **Connect**. The list then shows the repository with *ok* and the commit.
- **Authentication failed** → the token is missing, wrong, expired, or not allowed on this repository (step 1.4).
- **Repository not found** → check the URL; a token that cannot see the repository also gets this.
- **Unreachable** → the TimeOps server cannot reach github.com (proxy, firewall, DNS).

Later, use the plug icon on the row to test again (for example after renewing the token: **Infrastructure →
Credentials** → edit `github-gitops` → paste the new token → **Save**; leaving the token empty keeps the stored one).

## 4. The chart and the database

`apps/n8n` deploys n8n only (Deployment, Service, Ingress, its own Secret). It installs **no database**: it connects to
an existing PostgreSQL, for example the shared `postgres` CloudNativePG cluster from
[PostgreSQL with CloudNativePG](postgres-cnpg.md).

Add the workspace secret `N8N_ENCRYPTION_KEY` (a long random value, e.g. `openssl rand -hex 32`). **Never change
it**: n8n encrypts the credentials it stores in the database with it; a new key makes them unreadable.

The database is the shared CloudNativePG cluster `postgres` in namespace `postgres` (`databases/postgres.yaml`); n8n runs in `n8n`. The chart's defaults
already point there:

| Value | Default |
|---|---|
| `database.host` | `postgres-rw.postgres.svc` |
| `database.name` / `user` | `app` / `app` |
| `database.password` | `${{ secrets.POSTGRES_PASSWORD }}` (resolved by TimeOps inside the chart's Secret) |
| `n8n.encryptionKey` | `${{ secrets.N8N_ENCRYPTION_KEY }}` |

So the application only needs the variable group holding both secrets, and its domain in Values.

| Value | Default | Notes |
|---|---|---|
| `database.host` / `port` | `postgres-rw.postgres.svc` / `5432` | `<cluster>-rw.<namespace>.svc` |
| `database.name` / `user` | `app` / `app` | |
| `database.existingSecret` / `passwordKey` | empty / `password` | only when `database.password` is empty and the database is in n8n's namespace |
| `database.password` | `${{ secrets.POSTGRES_PASSWORD }}` | kept in the chart's own Secret |
| `database.ssl` | `true` | TLS without certificate check (CloudNativePG); `false` for a server without TLS |
| `n8n.encryptionKey` | `${{ secrets.N8N_ENCRYPTION_KEY }}` | **required**, never change it |
| `nodeSelector` | `{}` | any node |
| `image.tag` | `latest` | pin a version |

Check the chart locally before pushing:

```bash
helm lint apps/n8n --set n8n.encryptionKey=x
helm template n8n apps/n8n --set n8n.encryptionKey=x | grep '^kind:'
```

## 5. Deploy n8n from Git

**Applications → New application**, source **Git repository**:

| Field | Value |
|---|---|
| Cluster / Namespace | your cluster / `n8n` |
| Name | `n8n` |
| Repository | `my-gitops` |
| Path | `apps/n8n` |
| Revision | `main` (or a tag / commit SHA to pin it) |
| Variable groups | the group holding `POSTGRES_PASSWORD` and `N8N_ENCRYPTION_KEY` |
| Values | overrides of `apps/n8n/values.yaml`, e.g. below |

```yaml
domain: n8n.your-domain.com
n8n:
  tunnelUrl: https://n8n.your-domain.com
```

Passwords never appear in these values: the chart references `POSTGRES_PASSWORD` and `N8N_ENCRYPTION_KEY`, and
TimeOps fills them in its Secret at apply time.

**Create & plan**: the run fetches the revision (step **Fetch source**, with the commit), renders the chart and shows
what would change; then **Apply**. Each run records the exact commit, so **Run again** on an old run redeploys exactly
that commit. More: [applications from a Git repository](../applications/git.md).
