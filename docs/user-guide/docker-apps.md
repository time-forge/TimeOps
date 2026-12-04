# Docker apps

A **Docker app** is a Docker Compose file that TimeOps deploys to a server running Docker, without Kubernetes. TimeOps
connects over SSH, like it does for provisioning; nothing is installed on the server (no agent).

## 1. Prepare the server

- Add the server in **Servers** (SSH key or password, trusted host key).
- Install Docker: run the `docker` provisioning profile on it (**Servers → the server → Run a profile**), or install
  Docker and the Compose plugin yourself.
- The login user must reach Docker: either it is in the `docker` group (log in again after adding it), or it may run
  `sudo -n docker` without a password. TimeOps tries the first, then the second.

## 2. Add a Docker host

**Docker hosts → Add Docker host**, pick the server. TimeOps checks Docker right away and shows the Docker and Compose
versions, or why the check failed (no Docker, no access). **Check** again after fixing it.

## 3. Create a Docker app

**Docker apps → New Docker app**:

| Field | Value |
|---|---|
| Docker host | the host of step 2 |
| Name | lowercase letters, digits and `-` (e.g. `shop`): the compose project name on the server; it never changes |
| Start timeout | how long an apply waits for the services to run (and be healthy when they have a health check) |
| Compose file | your `compose.yaml` |

The compose file is stored encrypted. On the server it is written to `~/.timeops/docker/<name>/compose.yaml` (only
the login user can read it): relative paths and bind mounts (`./data:/data`) are inside that directory.

## 4. Plan, apply, uninstall

- **Plan** checks the file on the server and shows what an apply would do, container by container: **create**,
  **recreate** (the service restarts: a short interruption), **start**, **remove** (a service no longer in the file) or
  **unchanged**, and the images to pull. Nothing changes. **Apply this plan** on the plan's page applies exactly that
  file.
- **Apply** shows the same changes first, then writes the file, pulls the images and starts the services (`docker compose up -d --remove-orphans
  --wait`). Services removed from the file are stopped. The run fails if a service does not start in time.
- **Uninstall** runs `docker compose down`: the containers stop and are removed. **Volumes and the project directory
  are kept**; remove them on the server when you no longer need the data.

Every run has its steps and a live log, like application runs. Only one run at a time per Docker host, and not while
a provisioning run is working on the same server.

TimeOps never takes over a compose project it did not start: if a project with the same name already runs on the
server from another file, the run fails. Rename the app, or stop that project first.

## Containers

The app page shows the containers seen after the last run. TimeOps does not watch the server: press **Refresh** to
read them again (for example after a container crashed or was stopped by hand).

## Delete

Uninstall first, then delete. Deleting a deployed app is possible ("Forget"): TimeOps forgets it and the containers
keep running on the server.

## Not yet

Secrets (`${{ secrets.NAME }}`), environments, compose files from a Git repository, Docker Swarm and image builds come
later.
