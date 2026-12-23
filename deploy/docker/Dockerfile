# TimeOps platform: the Api with the React UI embedded, one container (docs/releases.md).
#   docker build -f deploy/docker/Dockerfile -t timeops .
#   openssl rand -base64 32 > timeops-master.key      # once: the master key, keep a copy apart from the data
#   docker run -d --name timeops -p 8080:8080 -v timeops-data:/data -e Encryption__MasterKey="$(cat timeops-master.key)" timeops
# Then open http://localhost:8080: the first visit creates the first system admin. Everything TimeOps keeps is in
# /data (SQLite database with the key ring, encrypted with the master key; Git cache): back it up as
# docs/user-guide/backup.md says. Without its master key a backup cannot be read.

# The UI: built on the build machine's architecture (its output is plain files), embedded into the Api by its build.
FROM --platform=$BUILDPLATFORM node:22-bookworm-slim@sha256:bb1bfa8eeb0ecbb463fc52f1b689d147b73f53cc57ab6cf0d22eb27504e27070 AS ui
WORKDIR /src/frontend
COPY frontend/package.json frontend/pnpm-lock.yaml frontend/pnpm-workspace.yaml ./
# pnpm in the version of package.json "packageManager".
RUN corepack enable && pnpm install --frozen-lockfile
COPY frontend/ ./
RUN pnpm build && test -f dist/index.html

# The Api: framework-dependent, cross-published for the target architecture (no emulation needed).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src
COPY backend/ ./backend/
COPY --from=ui /src/frontend/dist/ ./frontend/dist/
ARG TARGETARCH
# Releases pass the tag's version (release workflow); local builds stay 0.0.0-dev.
ARG VERSION=0.0.0-dev
# The commit it was built from, shown with the version (GET /api/v1/system): .git is not in the build context, so the
# release workflow passes it. Empty: no commit.
ARG REVISION=
RUN case "$TARGETARCH" in arm64) rid=linux-arm64 ;; *) rid=linux-x64 ;; esac \
    # Locked restore: every package must match backend's packages.lock.json files (version and hash).
    && dotnet publish backend/Src/TimeOps.Api -c Release -r "$rid" --self-contained false -p:Version="$VERSION" -p:SourceRevisionId="$REVISION" \
       -p:RestoreLockedMode=true -o /out \
    # No symbols. Settings come from the committed sample only (appsettings.json is ignored by Git and by
    # .dockerignore); the master key and other secrets come from the environment.
    && rm -f /out/*.pdb /out/appsettings.json /out/appsettings.Development.json \
    && mv /out/appsettings.Sample.json /out/appsettings.json

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4
ARG TARGETARCH
# helm renders charts (`helm template`), git fetches application sources, sqlite3 takes online backups
# (docs/user-guide/backup.md). helm is pinned and checked against the checksums published for that version.
ARG HELM_VERSION=v4.3.3
ARG HELM_SHA256_AMD64=6cdf79e68da335e67f615c89c9ff090ff4733dbfef5ee8fd5f93ffbdd7460656
ARG HELM_SHA256_ARM64=4df87b2eb63600185b960efb3eb16524e4cc50a0165555943639fae4ca462637
# Not pinned apt versions (DL3008): Debian removes old ones, so a pin breaks the build and misses its security fixes.
# No pipefail (DL4006): the one pipe starts with `echo`, and `sha256sum -c` decides.
# hadolint ignore=DL3008,DL4006
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl git sqlite3 \
    && case "$TARGETARCH" in arm64) sum="$HELM_SHA256_ARM64" ;; *) sum="$HELM_SHA256_AMD64" ;; esac \
    && file="helm-$HELM_VERSION-linux-${TARGETARCH:-amd64}.tar.gz" \
    && curl -fsSL -o "/tmp/$file" "https://get.helm.sh/$file" \
    && echo "$sum  /tmp/$file" | sha256sum -c - \
    && tar -xzf "/tmp/$file" -C /tmp \
    && install -m 0755 "/tmp/linux-${TARGETARCH:-amd64}/helm" /usr/local/bin/helm \
    && rm -rf /tmp/* \
    && apt-get purge -y curl && apt-get autoremove -y \
    && rm -rf /var/lib/apt/lists/* \
    && helm version --short
WORKDIR /app
COPY --from=build /out/ ./
RUN mkdir /data && chown app:app /data
# By name (DL3066): the user comes with the base image; Kubernetes sets the number (deploy/k8s/timeops.yaml).
# hadolint ignore=DL3066
USER app
# The base image listens on 8080 (ASPNETCORE_HTTP_PORTS). Behind a TLS proxy, set Network__TrustedProxies to the proxy's
# network so the sign-in cookie is marked Secure (docs/releases.md "Behind a proxy").
ENV ASPNETCORE_ENVIRONMENT=Production \
    ConnectionStrings__TimeOps="Data Source=/data/timeops.db;Default Timeout=30" \
    Sources__CacheDirectory=/data/sources
EXPOSE 8080
VOLUME /data
ENTRYPOINT ["/app/TimeOps.Api"]
