# Builds

A **build** turns a Dockerfile into a Docker image. TimeOps sends the code to one of your Docker hosts and builds it
there with BuildKit; the image stays in that host's Docker, ready for a Docker app to use (`image: shop-web:3f2a1b9c0d4e`).

Open **Source & build → Builds**.

## Start a build

1. Click **New build**.
2. **Source**: a connected [repository](repositories.md) and a revision (a branch, a tag or a commit; empty = the
   default branch). If your administrator allowed it, you can also pick **Directory on the TimeOps machine** and type
   an absolute path inside the allowed directories shown under the field.
3. **Docker host**: where the image is built and kept. The host needs Docker Engine 23 or later (it ships `buildx`).
4. Optional: **Context** (the folder sent to the builder, relative to the source; empty = the root), **Dockerfile**
   (relative to the context), **Image name** (default: the repository's or folder's name) and **Tag** (default: the
   first 12 characters of the commit, or `latest` for a directory), **Build without the cache**.
5. Click **Start build**. The build's page opens.

Files listed in the context's `.dockerignore` are not sent.

## Follow a build

The build's page shows the steps (Fetch source, Connect, Build image) and the log as it happens. Refreshing the page
or opening it later shows the same log: lines are stored as they arrive.

When it ends, the header shows the image (`name:tag`) and its id; **View image** opens the image's page on the Docker
host (its tags, the containers using it, its labels). The image carries labels saying which build made it and from which
commit (`docker image inspect` on the host shows them under `io.timeops.*` and `org.opencontainers.image.revision`). A failed build shows the builder's error line on top;
the log above it shows the step that failed.

- **Cancel build** stops the build on the host and removes its temporary files there.
- **Rebuild** starts a new build with the same settings. A branch is read again, so a rebuild picks up new commits.

One build runs on a Docker host at a time; starting another one there says which image is being built.

## Old images

Every image name keeps its **3 newest** images built by TimeOps on each host; when a build succeeds, older ones are
removed (step **Clean up images** in the log). An image a container still uses, running or stopped, is never removed,
and images TimeOps did not build (or another workspace built) are never touched. Only the tags builds gave are
counted: a tag you add yourself on **Docker host → Images → the image → Add tag** (for example `shop/web:prod`) stays. Change the number with the host
setting `Builds:ImagesToKeep` (`0` keeps everything):

```json
{ "Builds": { "ImagesToKeep": 5 } }
```

Built images are not on a registry: a removed tag cannot be pulled again. Keep the number high enough for the versions
you may want to go back to.

## For administrators: building from a directory

Directory builds are off until the host configuration lists the directories builds may read, for example in
`appsettings.json` or as environment variables:

```json
{ "Builds": { "PathRoots": [ "/srv/build-sources" ] } }
```

```bash
Builds__PathRoots__0=/srv/build-sources
```

Every file of the chosen directory (minus `.dockerignore`) is sent to the Docker host, so list only directories whose
content anyone in the workspace may read. Links that lead out of an allowed directory are refused.
