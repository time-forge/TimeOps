# Workspaces

A **workspace** holds everything one team or project works with: servers, Docker hosts, clusters, applications,
credentials, secrets, variables and environments. Nothing is shared between workspaces. A new installation has one,
**Default**.

## Switch workspace

The name of the workspace you are in is at the top of the left menu. Click it and pick another one: TimeOps opens that
workspace's Overview. You only see the workspaces you have a role in; system admins see all of them.

The address shows the workspace: `/w/team-a/servers` is the Servers page of the workspace whose slug is `team-a`. Send
such a link and it opens the same workspace for the other person, if they have a role in it. An older link without `/w/…`
opens the same page in the default workspace, and the address then shows `/w/default/…`.

"Workspace not found" means the workspace in the address does not exist, or you have no role in it. Use **Go to the
default workspace**, or ask a system admin to give you a role in it.

## Create a workspace

Only system admins can do this.

1. Click the workspace name at the top of the left menu and choose **Create workspace**.
2. Type a **name**, for example "Team A".
3. The **slug** is the workspace's part of the address (`/w/team-a`). Leave it empty and TimeOps makes one from the name.
   If you type one: lowercase letters, digits and hyphens, starting with a letter.
4. Press **Create workspace**. TimeOps opens the new workspace. It is empty: add servers, credentials and secrets to it.

Other people do not see the new workspace until you give them a role in it: **User management** → **Users**, the pencil
next to the person ([Users](users.md)).

## Rename a workspace

Open **Settings** → **General**, card **Workspace**. Change the name, the slug or the description and press **Save**.
Workspace admins and system admins can do this.

Changing the **slug** changes the address: links and bookmarks with the old `/w/…` stop working, so tell your team. The
**default** workspace keeps its slug `default`, because an address without `/w/…` opens it; its name can change.

## Delete a workspace

Only system admins can do this, and never for the default workspace.

1. Open the workspace, then **Settings** → **General**, card **Delete workspace**, and press **Delete workspace**.
2. Type the workspace's name and press **Delete**. TimeOps opens the default workspace.

TimeOps forgets everything it kept for the workspace: servers, Docker hosts, clusters, applications, runs and logs,
credentials, secrets, variables, environments and domains. It does **not** remove anything from your servers and
clusters: containers, Kubernetes resources and files keep running, and nothing manages them any more. Uninstall the
applications you no longer need before you delete the workspace.

Creating and renaming a workspace show in its **Audit log** (category Workspace). Deleting one is recorded for the whole
installation, with who did it and when.
