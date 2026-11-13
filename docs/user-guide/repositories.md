# Git repositories

A **repository** tells TimeOps where a Git repository lives and how to read it. Connect it once per workspace; later,
applications will deploy Helm charts and YAML straight from it (coming next). TimeOps only **reads**: it never pushes.

## Connect a repository

1. Open **Delivery → Repositories** and click **Connect repository**.
2. **Name**: lowercase letters, digits and `-` (e.g. `platform-charts`). It cannot be changed later.
3. **URL**: the HTTPS clone URL, e.g. `https://github.com/my-org/charts.git`. Do not put a username or token in the URL.
4. **Credential**:
   - **None (public repository)** for a public repository.
   - A **token** or **username & password** [credential](credentials.md) for a private one. Click **New** next to the
     picker to create it in place: kind **Token**, paste the token (see below), and leave **Username** empty unless
     your Git server needs a specific one.
5. Click **Test connection**. TimeOps asks the server for the default branch and shows the commit it points to, or
   why it failed.
6. Click **Connect**.

The token lives in the credential, stored encrypted and never shown again. Several repositories can share one
credential; to rotate the token, edit the credential on the **Credentials** page.

## Which token to create

A read-only token is enough. Tokens expire: when one does, **Test** shows *Authentication failed*; edit the credential
(**Infrastructure → Credentials**) and paste a new one.

| Host | Token | Permission | Username (empty = this default) |
|---|---|---|---|
| GitHub | Fine-grained personal access token (Settings → Developer settings) | Repository access to the repository, **Contents: Read** | `x-access-token` |
| GitLab | Project or group access token, deploy token, or personal access token | `read_repository` | `oauth2` (deploy token: its name) |
| Bitbucket Cloud | Repository or workspace access token | Repositories: Read | `x-token-auth` |
| Azure DevOps | Personal access token | **Code: Read** | any |
| Gitea / Forgejo | Access token | `read:repository` | your username |

A personal token stops working when its owner leaves. For teams, prefer a project / repository access token (GitLab,
Bitbucket) or, later, a GitHub App.

## Test results

| Result | What to do |
|---|---|
| *Connected. main is at 1a2b3c4* | Nothing: TimeOps can read the repository |
| *Authentication failed* | Wrong, expired or missing token, or the token has no read access to this repository. GitHub also answers this for a **private repository without a token** (your own `git clone` may still work: macOS keeps your login in the Keychain, which TimeOps never uses) |
| *Repository not found* | Check the URL. Private repositories also answer "not found" to a token without access |
| *Unreachable* | TimeOps cannot reach the server (DNS, firewall, proxy, TLS certificate) |
| *Revision not found* | The branch or tag does not exist |

The list shows the last test of each repository; click the plug icon to test again.

## Deleting

Deleting a repository removes it from TimeOps and clears TimeOps's local copy. Its credential stays on the
Credentials page (delete it there when nothing uses it). The repository on the Git server is not touched.
