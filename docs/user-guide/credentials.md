# Credentials

A **credential** is a login TimeOps keeps for you: an SSH key, a username and password, or a token. Save it once on
the **Credentials** page, then pick it by name wherever a login is needed: servers and Git repositories today,
container registries and webhooks later. Change it in one place and every server or repository that uses it gets the
new secret.

Secrets are stored encrypted and **never shown again**: not on the page, not in logs, not in the audit trail.

## Kinds

| Kind | What you enter | Used by |
|---|---|---|
| **SSH key** | Private key (paste or *Load from file*), passphrase if it has one; Ed25519, ECDSA or RSA of at least 2048 bits ([requirements](servers.md)) | Servers |
| **Username & password** | Username and password | Servers (they log in as the server's own SSH username), Git repositories over HTTPS |
| **Token** | Token, username optional | Git repositories (GitHub, GitLab, Bitbucket, Azure DevOps…) |

The **TimeOps key** (the SSH key TimeOps generates for each workspace) appears in the list too, marked *managed*. It
cannot be edited or deleted; the *TimeOps key* tab of the server dialog shows the command that installs it on a
server.

## Create a credential

1. Open **Configuration → Credentials** and click **New credential**.
2. **Name**: how you will find it, e.g. `github-bot` or `prod-deploy-key`. It cannot be changed later.
3. **Kind**, then the fields of that kind. **Description** is optional.
4. Click **Create**.

You can also create one without leaving a form: the credential picker in the server and repository dialogs has a
**New** button. The new credential is selected when you save it.

## Use it

- **Server**: in *Add server* / *Edit server*, choose the **Saved** tab and pick the credential (SSH key or username &
  password).
- **Git repository**: in *Connect repository*, pick it under **Credential** (token or username & password). Choose
  *None* for a public repository.

## Change a secret (rotate)

Edit the credential and enter the new password, token or key. Leave the secret empty to keep the stored one (for
example to change only the description). The next connection of every server and repository that uses it takes the
new secret: test a repository with the plug icon to check.

## Delete

The **Used by** column lists the servers and repositories that use a credential. A credential in use cannot be deleted:
pick another credential there first. Deleting a server or repository never deletes the credential it used.

A password or key typed directly into the server form without *Save as reusable credential* is private to that server:
it is not listed here and is removed together with the server.

## Upgrading from an older version

Repositories connected before credentials existed stored their token themselves. TimeOps moves each one into a token
credential named `<repository>-token` the first time it starts after the upgrade; nothing to do.
