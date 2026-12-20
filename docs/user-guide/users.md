# Users

System admins add the people who can sign in to TimeOps.

## Add a user

1. Open **Administration** → **Users** in the menu. Only system admins see it.
2. Press **New user**, type the person's email and a password: at least 8 characters with upper and lower case, a digit and
   a symbol.
3. Choose the **Role**:
   - **User** or **Admin**: in the workspace. With several workspaces, tick the ones the role is for.
   - A role [you added](#add-a-role): the same way.
   - **System admin**: admin in every workspace; also manages users and the installation.
4. Press **Create user** and give the person the password yourself. TimeOps sends no email.

## What each role may do

Nobody sees a workspace they have no role in. The **User** column shows what a new installation starts with; a system admin
can [change it](#choose-what-a-role-may-do). Roles you add start with reading only.

| | User | Admin | System admin |
|---|---|---|---|
| See everything in the workspace: servers, applications, runs, logs, secret names | yes | yes | yes |
| Plan, apply, start, stop, restart existing applications; run builds of saved repositories and pipelines | yes | yes | yes |
| Apply, start, stop or cancel in a **protected** environment | no | yes | yes |
| Create, change, uninstall and delete applications | no | yes | yes |
| Change servers, Docker hosts, clusters, domains, environments, repositories, pipelines, credentials, secrets | no | yes | yes |
| Open terminals, use server files, see secret values | no | yes | yes |
| Create and delete workspaces, manage users and roles | no | no | yes |

Everyone in the workspace can read application files (compose, YAML, Helm values) and logs. Keep passwords in **Secrets**,
not in those files.

Buttons show for everyone, also for people who may not use them: TimeOps then answers that the role does not allow it.

## Add a role

1. Open **Administration** → **Roles** and press **New role**. Only system admins see it.
2. Type a name in plain letters, for example "Developer" or "Team Lead". It cannot be changed later. Press **Create role**. Its page opens.
3. Tick what it may do, see below, and press **Save** at the top. Until then its people can only read.
4. Give it to people under **Users**: it is in the **Role** list now.

**Delete** on the role's page works only when nobody has the role: give them another one first. **User**, **Admin** and
**System admin** cannot be deleted.

## Choose what a role may do

1. Open **Administration** → **Roles** and press the role: **User** or one you added.
2. Tick what people with the role may do. An orange note says why to think twice about a permission.
3. Press **Save**.

It is the same in every workspace and counts at once. Taking **Terminal** away also closes the terminals these people have
open. **Admin** and **System admin** may always do everything.

## Change a role

Press the pencil at the end of the user's row, choose the role and press **Save**. It counts at once; the person does not
need to sign in again. Terminals they have open are closed. You cannot change your own role: another system admin does that.

## Lock or unlock a user

Lock someone who is away, or whose account may be in the wrong hands. Press the lock at the end of their row and confirm.

- They are signed out at once and cannot sign in. Their access tokens stop working and their terminals close.
- Runs already started go on.
- Their roles and tokens are kept. Press the open lock to unlock: they sign in again with the same password. If someone
  else may know it, have them change it, and revoke their access tokens.

## Reset two-factor authentication

For someone who lost their phone and their recovery codes. A green **2FA** badge shows who uses
[two-factor authentication](two-factor.md).

1. **Make sure it is really them who asks**, for example with a call. Someone who stole the password would ask the same.
2. Press the crossed-out shield at the end of their row and confirm.
3. They sign in with their password alone. Have them set up two-factor again right away. After 5 wrong codes they have to
   wait up to 5 minutes first.

They are signed out everywhere within 5 minutes and their terminals close. Their password and access tokens stay as they
are. The reset is in the [audit log](audit-log.md) as `user.two_factor_reset`. You cannot reset your own here: set it up
again on your account page, or ask another system admin.

## Delete a user

For someone who left for good. Press the bin at the end of their row, type their email and confirm. They are signed out at
once, and their roles and access tokens are deleted. **This cannot be undone.** The [audit log](audit-log.md) keeps their
name.

You cannot lock or delete yourself: another system admin does that. If the only system admins locked each other,
[reset the password on the host](reset-password.md): that unlocks too.

## Passwords

People [change their own password](change-password.md); a forgotten one is
[reset on the host](reset-password.md).
