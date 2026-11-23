# Releases and the container image

TimeOps ships as **one container image**: the Api with the React UI embedded (`deploy/docker/Dockerfile`), published to
Docker Hub as `ghcr.io/time-forge/timeops` for `linux/amd64` and `linux/arm64`.

## Run the image

```bash
docker run -d --name timeops -p 8080:8080 -v timeops-data:/data ghcr.io/time-forge/timeops:latest
```

Open `http://localhost:8080`: the first visit creates the first `system admin`.

| | |
|---|---|
| Port | `8080` (HTTP) |
| Data | `/data`: the SQLite database `timeops.db` (with the key ring) and the Git cache `sources/`. Mount a volume; back it up as [the backup guide](user-guide/backup.md) says |
| User | `app` (uid 1654), not root |
| Tools in the image | `helm` (pinned, checksum checked), `git`, `sqlite3` (online backups: `docker exec timeops sqlite3 /data/timeops.db "VACUUM INTO '/data/backup.db'"`) |
| PostgreSQL | `-e Database__Provider=postgres -e ConnectionStrings__TimeOps="Host=…;Database=timeops;Username=…;Password=…"` |
| Behind a TLS proxy | `-e ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, so the sign-in cookie is marked `Secure` |

With SQLite, run **one** container per database (a Kubernetes Deployment with `strategy: Recreate`); more replicas need
PostgreSQL.

## Build it locally

```bash
docker build -f deploy/docker/Dockerfile -t timeops .
docker run --rm -p 8080:8080 -v timeops-data:/data timeops
```

The Dockerfile builds the UI (`pnpm build`), embeds `frontend/dist` into `TimeOps.Api` (`TimeOps.Api.csproj`,
`Extensions/WebUi.cs`) and cross-publishes the Api for the target architecture. Outside Docker, `dotnet build` embeds
`frontend/dist` too when it exists; without it the Api serves the API only (development uses the Vite dev server).

## Make a release

A **git tag is the only source of the version**: nothing in the repository is edited to change it. Local builds report
`0.0.0-dev` (`backend/Directory.Build.props`); the release build passes the tag's version (`-p:Version=X.Y.Z`).

**Tag format:** `v` + [Semantic Versioning](https://semver.org) `MAJOR.MINOR.PATCH`, optionally with a pre-release
suffix: `v0.1.0`, `v0.1.1`, `v0.2.0-rc.1`. `0.1.0`, `v0.1` or `release-1` are rejected.

1. Merge what ships into `main`.
2. Tag the commit on `main` and push the tag (or GitHub: Releases → Draft a new release → new tag):

   ```bash
   git tag v0.1.0 && git push origin v0.1.0
   ```

3. `.github/workflows/release.yml` does the rest:
   - checks the tag format and that the commit is on `main`;
   - runs the backend tests on SQLite and PostgreSQL, and the frontend lint and typecheck;
   - builds the image for amd64 and arm64 on native runners, smoke-tests each one (UI, setup endpoint, tools) and pushes
     it by digest;
   - once everything passed, tags the multi-arch image `X.Y.Z`, `X.Y` and `latest` (a pre-release gets `X.Y.Z` only);
   - creates the GitHub Release with generated notes and the `docker pull` command.

A failing step publishes no tag: the per-architecture digests pushed before the tests finished stay untagged.

**Repository secrets** (Settings → Secrets and variables → Actions): `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN` (a
Docker Hub personal access token with Read & Write on `ghcr.io/time-forge/timeops`).

## Updating the pinned helm

The image installs helm `HELM_VERSION` and checks it against `HELM_SHA256_AMD64` / `HELM_SHA256_ARM64` in the
Dockerfile. To move to a new version, take both values from `https://get.helm.sh/helm-<version>-linux-<arch>.tar.gz.sha256sum`,
and keep the `helm-cli` provisioning profile's default version in step.
