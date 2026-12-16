# Users

System admins add the people who can sign in to TimeOps.

## Add a user

1. Open **Users** at the bottom of the menu. Only system admins see it.
2. Press **New user**, type the person's email and a password: at least 8 characters with upper and lower case, a digit and
   a symbol.
3. Choose the **Role**:
   - **User** or **Admin**: in the workspace. With several workspaces, tick the ones the role is for.
   - **System admin**: admin in every workspace; also manages users and the installation.
4. Press **Create user** and give the person the password yourself. TimeOps sends no email.

## What each role may do

Nobody sees a workspace they have no role in. The **User** column shows what a new installation starts with; a system admin
can [change it](#choose-what-user-may-do).

| | User | Admin | System admin |
|---|---|---|---|
| See everything in the workspace: servers, applications, runs, logs, secret names | yes | yes | yes |
| Plan, apply, start, stop, restart existing applications; run builds of saved repositories | yes | yes | yes |
| Apply, start, stop or cancel in a **protected** environment | no | yes | yes |
| Create, change, uninstall and delete applications | no | yes | yes |
| Change servers, Docker hosts, clusters, domains, environments, repositories, credentials, secrets | no | yes | yes |
| Open terminals, use server files, see secret values | no | yes | yes |
| Create and delete workspaces, manage users | no | no | yes |

Everyone in the workspace can read application files (compose, YAML, Helm values) and logs. Keep passwords in **Secrets**,
not in those files.

Buttons show for everyone, also for people who may not use them: TimeOps then answers that the role does not allow it.

## Choose what User may do

1. Open **Users** → **Roles**. Only system admins see it.
2. Tick what people with the role **User** may do. An orange note says why to think twice about a permission.
3. Press **Save**.

It is the same in every workspace and counts at once. Taking **Terminal** away also closes the terminals these people have
open. **Admin** and **System admin** may always do everything.

## Change a role

Press the pencil at the end of the user's row, choose the role and press **Save**. It counts at once; the person does not
need to sign in again. Terminals they have open are closed. You cannot change your own role: another system admin does that.

## Not possible yet

Locking and deleting a user. People [change their own password](change-password.md); a forgotten one is
[reset on the host](reset-password.md).
