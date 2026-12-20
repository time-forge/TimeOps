# Choose the menus your team sees

TimeOps manages two runtimes: **Docker** (Docker hosts and Docker apps) and **Kubernetes** (clusters, applications,
charts). A new workspace shows the Docker menus only; an admin turns on Kubernetes (or both) when the team needs it.
**Environments** sit under Overview and show in every mode: Docker and Kubernetes apps share them.

## Change it

1. Open **Settings** (tab **General**).
2. In **Navigation**, pick one:
   - **Docker** (the default): the Kubernetes section is hidden.
   - **Kubernetes**: the Docker section is hidden.
   - **All**: Docker and Kubernetes menus.

The **Home** switch at the top follows it too: it lists the Docker hosts, the clusters, or both.

The choice is saved for the whole workspace: everyone in it sees the same menu. Admins can change it,
and users whose role allows **Workspace settings**; for others TimeOps answers that the role does not allow it.

## What it does not do

- Nothing is deleted or stopped. Hosts, clusters and applications keep running and keep their data.
- A link to a hidden page (from Runs, Domains or a bookmark) still opens it.
- Shared menus (Servers, Files, Repositories, Domains, Runs, Monitoring, Variable groups, Variables, Secrets, Credentials) are always shown.
