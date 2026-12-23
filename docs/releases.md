# Releases and the container image

TimeOps ships as **one container image**: the Api with the React UI embedded (`deploy/docker/Dockerfile`), published to
GitHub's container registry as `ghcr.io/time-forge/timeops` for `linux/amd64` and `linux/arm64`.

## Install on a server

For users: [install](user-guide/server/install.md), [update](user-guide/server/update.md),
[troubleshooting](user-guide/server/troubleshooting.md).

On a Linux server (amd64 or arm64), `deploy/docker/install.sh` does the steps of [Run the image](#run-the-image) below:

```bash
curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/install.sh -o install.sh
sudo sh install.sh --version v0.1.0-dev.N       # needed until there is a stable release (the default without it)
```

It installs Docker when missing (`get.docker.com`), creates the master key once in `/etc/timeops/master.env` (mode
0600, never printed, never replaced), pulls the image, writes `/opt/timeops/compose.yaml` and runs it as the compose project
`timeops` (container `timeops` on `0.0.0.0:8080`, `--port` to change; volume `timeops-data`;
`Network__TrustedProxies` = the subnet of its network, for the proxy), then waits for `/readyz`. An older install (a plain
`docker run` container) is replaced on the next run; data and key stay. **Run it again to upgrade** (`--version` the new
release): it first backs up the database into the volume (`/data/backups/timeops-<time>.db`), then replaces the
container. If the volume exists but the key file does not, it stops instead of creating a key that cannot read the
database: put the saved key back first.

After the install: save the key apart from the server (`sudo cat /etc/timeops/master.env`), open
`http://<server-ip>:8080` and create the first admin. Docker publishes the port past `ufw`/`firewalld`; only the cloud firewall (security group) limits it.
The page is plain HTTP: put TimeOps behind a domain with HTTPS before real use. **A domain through TimeOps' own proxy:**
add this server (Servers), add it as a Docker host, install its proxy, then **Settings → Instance domain** (system
admins): pick the proxy, type the domain (its DNS record pointing to the server), save. The project and service names
`timeops` are what Settings looks for: keep them.

The install stops before changing anything when the port is taken (by another container or a process on the
server) and names it: run it again with `--port <free port>`.

Once the domain works, close the port in the cloud firewall:
[steps](user-guide/server/install.md#close-the-port). The proxy does not use it.

The compose network has only IPv4, so TimeOps cannot reach a server by its IPv6 address until the container joins a
network with IPv6: [steps](user-guide/server/troubleshooting.md#network-is-unreachable-when-adding-a-server-by-ipv6).

**Remove it** with `deploy/docker/uninstall.sh`. `sudo sh uninstall.sh` removes the container and keeps the volume and
the master key (install.sh starts TimeOps again on the same data). `sudo sh uninstall.sh --purge` asks you to type
`delete`, copies the database to `/root/timeops-final-<time>.db`, then deletes the container, the volume, the master
key, the compose file and the images (`--yes` skips the question). Docker and the apps TimeOps deployed are never touched.

## Run the image

```bash
openssl rand -base64 32 > timeops-master.key    # once: the master key (see below)
docker run -d --name timeops -p 8080:8080 -v timeops-data:/data \
  -e Encryption__MasterKey="$(cat timeops-master.key)" ghcr.io/time-forge/timeops:<version>
```

`<version>`: the newest release, from [Releases](https://github.com/time-forge/TimeOps/releases) or
the [image page](https://github.com/time-forge/TimeOps/pkgs/container/timeops)
(a tag like `X.Y.Z` or `X.Y.Z-dev.N`). Always a fixed version, never `latest`: pre-releases get no `latest` tag, and a
fixed tag decides when you upgrade.

Open `http://localhost:8080`: the first visit creates the first `system admin`.

**The master key is required.** TimeOps encrypts every stored secret, and the keys that do it are kept in the database
encrypted with this master key. Without it the container does not start (the log says what to set); with another one
it refuses the database. Save the key (the 44-character string in `timeops-master.key`) in a password manager,
**apart from the data and its backups**: a backup is only readable with it, and the same string starts TimeOps on
another server.

The variable shows in `docker inspect`; TimeOps removes it from its own environment once read, so the processes it
starts (helm, git) never see it. On a server, pass it from a file only root can read instead of typing it:
`--env-file /etc/timeops/master.env` (one line `Encryption__MasterKey=<key>`, mode 0600).

(Kubernetes: a Secret mounted the same way, see below.)

| | |
|---|---|
| Port | `8080` (HTTP) |
| Data | `/data`: the SQLite database `timeops.db` (with the key ring, encrypted with the master key) and the Git cache `sources/`. Mount a volume; back it up as [the backup guide](user-guide/backup.md) says |
| Master key | **Required**: `-e Encryption__MasterKey=<openssl rand -base64 32>` (or `--env-file`). Never in the database or in a committed `appsettings.json`; keep a copy apart from it |
| Health | `GET /healthz` (liveness: the process only) and `GET /readyz` (readiness: the database answers, else 503); anonymous, body `Healthy` / `Unhealthy` only. `deploy/k8s/timeops.yaml` uses them as probes |
| User | `app` (uid 1654), not root |
| Tools in the image | `helm` (pinned, checksum checked), `git`, `sqlite3` (online backups: `docker exec timeops sqlite3 /data/timeops.db "VACUUM INTO '/data/backup.db'"`) |
| PostgreSQL | `-e Database__Provider=postgres -e ConnectionStrings__TimeOps="Host=…;Database=timeops;Username=…;Password=…"` |
| Cache | In memory by default. Several replicas can share a Redis: `-e Cache__Provider=redis -e Cache__Redis__ConnectionString="redis:6379,password=…"` (the connection string may hold a password: environment or Secret only). A wrong value stops the start |
| Behind a TLS proxy | `-e Network__TrustedProxies=<the proxy's network>`, so the sign-in cookie is marked `Secure` and the client IP is real: [Behind a proxy](#behind-a-proxy) |

With SQLite, run **one** container per database (a Kubernetes Deployment with `strategy: Recreate`); more replicas need
PostgreSQL.

## Behind a proxy

A proxy tells TimeOps who the client is (`X-Forwarded-For`) and that the page is HTTPS (`X-Forwarded-Proto`). Anyone can
write these headers, so TimeOps reads them only from connections that come from `Network:TrustedProxies`: networks in
CIDR notation separated by commas (`172.20.0.0/16,198.51.100.0/24`; one address is `/32`). **Empty (the default): the
headers are ignored**, which is right when TimeOps is opened on its port. An invalid value, or `/0`, stops the start.
Restart after changing it.

| Deployment | `Network__TrustedProxies` | Also needed for the real client IP |
|---|---|---|
| Port only (`http://<server-ip>:8080`), development | empty | nothing: the client connects directly |
| `install.sh` + Settings → Instance domain | filled in by `install.sh`: the subnet of `timeops_default`, where the proxy joins TimeOps | nothing |
| Your own proxy on Docker | the subnet of the network it shares with TimeOps: `docker network inspect -f '{{range .IPAM.Config}}{{.Subnet}} {{end}}' <network>` | nothing |
| A CDN or tunnel in front of the proxy | the proxy's network **and** the CDN's published ranges (a tunnel: its container's network) | Your own proxy must trust the CDN too (Traefik: `entryPoints.<name>.forwardedHeaders.trustedIPs`). The proxy TimeOps installs has no such setting yet (SEC-13 in `docs/security.md`): behind a CDN, TimeOps sees the CDN's address |
| Kubernetes | the pod network (k3s: `10.42.0.0/16`, set in `timeops.yaml`); an ingress controller on the host network: the node addresses | `externalTrafficPolicy: Local` on the ingress controller's Service, or it sees a node's address |

- **Every machine in a trusted network is trusted.** On Docker that includes the network's gateway address, which
  connections started on the server itself (an SSH tunnel to the published port) can show. Connect only the proxy to
  TimeOps' network. On Kubernetes it is every pod: limit who reaches the TimeOps pod with a NetworkPolicy.
- **The network was recreated** (`docker compose down`, then up) and got another subnet? Run `install.sh` again. Until
  then the headers are ignored: TimeOps works, but sees the proxy as the client and the cookie is not marked `Secure`.
- **Upgrading from a version that used `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`:** on its own it no longer has an effect (a
  warning in the log says so). `install.sh` from the new release replaces it. With `docker run` or Kubernetes, set
  `Network__TrustedProxies` yourself: changing only the image tag is not enough.
- **HSTS** is the proxy's job: the HSTS switch of the domain (Settings → Instance domain).

## Run on Kubernetes

`deploy/k8s/timeops.yaml` installs TimeOps with `kubectl` (a Helm chart comes later): namespace `timeops`, a 10Gi
volume for `/data`, one pod (`Recreate`), a Service on port 8080, and a commented-out Ingress.

```bash
MASTER_KEY=$(openssl rand -base64 32)      # once: the master key (44 characters), not kept in the shell history
echo "Save the key below in your password manager (needed to restore backups):"
echo "$MASTER_KEY"                         # save it now, apart from the backups
kubectl create namespace timeops
kubectl -n timeops create secret generic timeops-master-key --from-literal=master.key="$MASTER_KEY"
unset MASTER_KEY
# forgot to save it? while the cluster runs:
#   kubectl -n timeops get secret timeops-master-key -o jsonpath='{.data.master\.key}' | base64 -d; echo
# first: replace <version> in the image of deploy/k8s/timeops.yaml with the newest release
kubectl apply -f deploy/k8s/timeops.yaml
kubectl -n timeops rollout status deploy/timeops
kubectl -n timeops port-forward svc/timeops 8080:8080
```

The Secret `timeops-master-key` reaches the pod as the environment variable `Encryption__MasterKey` (`secretKeyRef`),
which TimeOps removes from its environment once read (helm and git never inherit it); the Secret is created by
hand so the key never sits in the manifest or in Git. The saved string is all you need later: the same commands with
the same string re-create the Secret on another server ([Move to another server](#move-to-another-server)). Read it
back from the cluster when needed:
`kubectl -n timeops get secret timeops-master-key -o jsonpath='{.data.master\.key}' | base64 -d`.

1. Open `http://localhost:8080` and create the first admin.
2. Expose it: uncomment the Ingress, set the host, apply again. Behind Traefik and Cloudflare Tunnel no TLS section is
   needed. `Network__TrustedProxies` must be the cluster's pod network (already set for k3s): [Behind a proxy](#behind-a-proxy).
3. Optional, to deploy into this same cluster: the file creates a ServiceAccount `timeops` bound to `cluster-admin` and
   a long-lived token for it. Build a kubeconfig from the token and import it (**Clusters → Import kubeconfig**):

   ```bash
   ns=timeops
   ca=$(kubectl -n $ns get secret timeops-token -o jsonpath='{.data.ca\.crt}')
   token=$(kubectl -n $ns get secret timeops-token -o jsonpath='{.data.token}' | base64 -d)
   cat <<EOF > timeops-in-cluster.kubeconfig
   apiVersion: v1
   kind: Config
   clusters:
     - name: in-cluster
       cluster:
         server: https://kubernetes.default.svc
         certificate-authority-data: $ca
   users:
     - name: timeops
       user:
         token: $token
   contexts:
     - name: in-cluster
       context: { cluster: in-cluster, user: timeops }
   current-context: in-cluster
   EOF
   ```

   `https://kubernetes.default.svc` works only for the TimeOps running in that cluster; another TimeOps uses the API
   address (`https://<node>:6443`). The file is a credential: import it, then delete it. Revoke it by deleting the
   Secret `timeops-token`. Not needed? Delete the ServiceAccount, its ClusterRoleBinding and the token from the file
   before applying.

**Upgrade:** change the image tag in the file and apply again; the old pod stops before the new one starts, and the
database migrates on start. Back up `/data` first ([backup guide](user-guide/backup.md)). Do not let a TimeOps
deploy itself: the apply restarts the pod running it, and the run ends `interrupted`. Coming from a version without
the master key: [the section below](#upgrade-from-a-version-without-the-master-key) first.

## Upgrade from a version without the master key

Versions up to **0.1.0-dev.3** kept TimeOps' encryption keys in the database unencrypted; **0.1.0-dev.4** and newer
require a master key. The upgrade keeps everything: on its first start with a master key, the new version encrypts the existing
keys (log: `Protected N Data Protection keys with master key <id>: they were stored unencrypted`). Every stored
credential, secret and kubeconfig stays readable and nobody is signed out.

| If you… | Then |
|---|---|
| start the new version **without** a master key | it does not start (`Encryption:MasterKey is required …`) and changes nothing: add the key, start again |
| go **back** to the old version after the new one ran | the old version cannot read the encrypted keys: every secret is unreadable. Only the backup of step 1 brings it back |
| lose the master key later | the database and every backup taken after the upgrade lose all their secrets: store the key in two places |

1. **Back up** the database ([backup guide](user-guide/backup.md)). It is the only way back to the old version.
2. **Create the master key** once and store it in a password manager (and a second safe place):

   ```bash
   openssl rand -base64 32 > timeops-master.key
   ```

3. **Start the new version with the key.**

   Docker: recreate the container with the new image and the key (same volume):

   ```bash
   docker stop timeops && docker rm timeops
   docker run -d --name timeops -p 8080:8080 -v timeops-data:/data \
     -e Encryption__MasterKey="$(cat timeops-master.key)" ghcr.io/time-forge/timeops:<new version>
   ```

   Kubernetes: create the Secret, then apply the current `deploy/k8s/timeops.yaml` (it mounts the Secret) with the new
   image tag. The Secret first: without it the new pod stays in `ContainerCreating` (missing volume).

   ```bash
   read -rs MASTER_KEY        # paste the key string, Enter
   kubectl -n timeops create secret generic timeops-master-key --from-literal=master.key="$MASTER_KEY"
   unset MASTER_KEY
   kubectl apply -f deploy/k8s/timeops.yaml        # image: …/timeops:<new version>
   kubectl -n timeops rollout status deploy/timeops
   ```

4. **Check**: the log of the first start has the `Protected N …` line, then sign in and use something that reads a
   secret (**Test** on a server or a cluster).

   ```bash
   docker logs timeops 2>&1 | grep -i 'master key'                         # Docker
   kubectl -n timeops logs deploy/timeops | grep -i 'master key'           # Kubernetes
   ```

5. Delete `timeops-master.key` from the machine once it is stored safely. From now on the database and the master key
   belong together: a restore needs both.

## Move to another server

What moves: the **database** (a backup) and the **master key** (the string from your password manager). They only
work together: the new server must run with the same key, or TimeOps stops at start and names both key ids.

1. **Back up** the database on the old server ([backup guide](user-guide/backup.md): `VACUUM INTO`, or the encrypted
   nightly backup of [Back up TimeOps to S3 storage](user-guide/walkthroughs/timeops-backup-s3.md), decrypted
   with age). Note the master key id the old server logs (`kubectl -n timeops logs deploy/timeops | grep 'master key'`).
2. **New server: the master key as a Secret**, from the saved string (`read -rs` keeps it off the screen and out of
   the shell history):

   ```bash
   kubectl create namespace timeops
   read -rs MASTER_KEY        # paste the 44-character key, Enter
   kubectl -n timeops create secret generic timeops-master-key --from-literal=master.key="$MASTER_KEY"
   unset MASTER_KEY
   ```

3. **Install** with the same manifest (`kubectl apply -f deploy/k8s/timeops.yaml`, image 0.1.0-dev.4 or newer, the same
   version or newer than the old server).
4. **Put the backup in**: [Restore → Kubernetes](user-guide/backup.md#kubernetes-1), SQLite steps (scale to 0,
   temporary pod, move the new empty database aside, `kubectl cp` the backup to `/data/timeops.db`,
   `chown 1654:1654`, scale to 1).
5. **Check**: the first log line about the key ring names the **same master key id** as the old server; sign in with
   the old accounts and **Test** a server or a cluster (it decrypts their credentials).

Docker instead of Kubernetes: put the backup as `timeops.db` in the new volume, then start the container with
`-e Encryption__MasterKey=<the saved string>` (or the key file) and the same or a newer image.

## Verify an image

Every released image (`X.Y.Z`, and the tags that point to it) is **signed** and carries a **build attestation**, made
by the release workflow with the run's own GitHub identity (Sigstore, keyless: there is no key to leak). A valid
signature proves the image was built by `release.yml` of this repository from a `v…` tag, and not changed since. Check
it before you install or upgrade, with either tool:

```bash
# GitHub CLI: the attestation (who built it, from which commit and workflow)
gh attestation verify oci://ghcr.io/time-forge/timeops:<version> --repo time-forge/TimeOps

# cosign: the signature
cosign verify ghcr.io/time-forge/timeops:<version> \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  --certificate-identity-regexp '^https://github\.com/time-forge/TimeOps/\.github/workflows/release\.yml@refs/tags/v'
```

Both fail for an image built anywhere else. The same attestation is attached to the GitHub release as
`timeops-<version>.sigstore.json` (a Sigstore bundle), for checks without the registry's copy:
`gh attestation verify oci://ghcr.io/time-forge/timeops:<version> --repo time-forge/TimeOps --bundle timeops-<version>.sigstore.json`.
Its signed SLSA provenance is attached once more as `timeops-<version>.intoto.jsonl` (the in-toto envelope alone, one
JSON line), the format SLSA tools read; it is not a second, separate attestation.

The image also carries, per architecture, an **SBOM** (SPDX: every package in it) and the **full build provenance**
(BuildKit, `mode=max`: base images, build arguments, the source commit). Read them with:

```bash
docker buildx imagetools inspect ghcr.io/time-forge/timeops:<version> --format '{{ json (index .SBOM "linux/amd64").SPDX }}'
docker buildx imagetools inspect ghcr.io/time-forge/timeops:<version> --format '{{ json (index .Provenance "linux/amd64").SLSA }}'
```

Images published before 0.1.0-dev.2 are not signed.

## Build it locally

```bash
docker build -f deploy/docker/Dockerfile -t timeops .
docker run --rm -p 8080:8080 -v timeops-data:/data -e Encryption__MasterKey="$(cat timeops-master.key)" timeops
```

The Dockerfile builds the UI (`pnpm build`), embeds `frontend/dist` into `TimeOps.Api` (`TimeOps.Api.csproj`,
`Extensions/WebUi.cs`) and cross-publishes the Api for the target architecture. Outside Docker, `dotnet build` embeds
`frontend/dist` too when it exists; without it the Api serves the API only (development uses the Vite dev server).

## Continuous integration

`.github/workflows/ci.yml` runs on **every pull request** (Dependabot's included), on **pushes to `main`**, and by hand
(**Actions → CI → Run workflow**, on any branch). A change to docs only (`**.md`, `docs/`, `.claude/`) starts no run. It
uses `pull_request`, never `pull_request_target`: a fork's code gets a read-only token and no secrets. A new push to a
pull request cancels its older run. The checks that gate a version are the release's (`release.yml`), on the tagged
commit. CI publishes nothing:

- backend tests on SQLite and PostgreSQL (both run to the end, so one failing database does not hide the other);
- frontend lint, typecheck, unit tests (`pnpm test`) and the production build;
- hadolint on `deploy/docker/Dockerfile` (a rule that does not fit is ignored next to the line, with the reason);
- Gitleaks over the whole git history (`.github/scripts/gitleaks.sh`; a finding fails the run, printed redacted; a
  checked finding that is no secret goes into `.gitleaksignore` by fingerprint, with the reason);
- **locked restore**: every `dotnet` job (GitHub Actions sets `CI=true`, `backend/Directory.Build.props`) and the
  image build restore against the committed `packages.lock.json` files: a package whose version or hash differs, or a
  lock file left out of date, fails the run;
- **dependency audit**: `dotnet list package --vulnerable --include-transitive` fails the run on any NuGet package with
  a known vulnerability, `pnpm audit --audit-level high` on a high or critical one in `pnpm-lock.yaml`. Fix it by
  raising the version in `backend/Directory.Packages.props` or `frontend/package.json` (a transitive package:
  raise the one that brings it in, or reference the fixed version directly); an advisory published after the last run turns a pull request red that did not cause it;
- **code coverage** on the SQLite run only (both databases run the same code through EF Core, so their reports are the
  same): a table of line and branch coverage per assembly on the run's summary page, and the HTML report as the
  artifact `coverage-report` (kept 14 days). It is a report: low coverage never fails the run. The numbers merge the
  seven test projects (a line counts as covered when any of them runs it); EF migrations, test projects and generated
  code are left out (`backend/coverage.settings.xml`). Locally: [testing](developer-guide/testing.md#code-coverage).

**README badges:** the release's status, and the line coverage of the newest release (`badge_linecoverage.svg`;
`badge_branchcoverage.svg` is drawn too but not shown in the README; both drawn by `.github/scripts/coverage-badge.sh`: whole percents
rounded half up, 95.5 → 96). After the tests and images passed, the job `release` force-pushes them as the one commit
of the branch `badges` (`.github/scripts/push-badges.sh`); a failed release leaves the last ones. Never merge `badges`.
To redraw them without running tests, after a change to how they look: **Actions → Coverage badges → Run workflow**
(`badges.yml`, the numbers of the newest successful release or hand-run CI on `main`). The badges are visible to
whoever can read the repository.

**Security practices:** `.github/workflows/scorecard.yml` runs [OpenSSF Scorecard](https://scorecard.dev) every Monday
and by hand (**Actions → Scorecard → Run workflow**): a score per check on the run's summary page, the JSON as an
artifact, and the results published to the Scorecard API, which serves the README badge and the
[viewer](https://scorecard.dev/viewer/?uri=github.com/time-forge/TimeOps). Publishing accepts only a job that uses
allowed actions and no `run` steps, so the summary table is a job of its own. Checks that a single maintainer cannot
reach (Code-Review, Contributors) stay at 0; Maintained counts once the repository is 90 days old.

## Make a release

A **git tag is the only source of the version**: nothing in the repository is edited to change it. Local builds report
`0.0.0-dev` (`backend/Directory.Build.props`); the release build passes the tag's version (`-p:Version=X.Y.Z`) and its
commit (Docker build argument `REVISION` → `-p:SourceRevisionId`, because `.git` is not in the build context). Both
show at the bottom of the sidebar and in `GET /api/v1/system` ([API](api/system.md)).

**Tag format:** `v` + [Semantic Versioning](https://semver.org) `MAJOR.MINOR.PATCH`, optionally with a pre-release
suffix: `v0.1.0`, `v0.1.1`, `v0.2.0-rc.1`. `0.1.0`, `v0.1` or `release-1` are rejected.

1. Merge what ships into `main`.
2. On GitHub: **Releases → Draft a new release**. Choose a tag → type the new tag (`v0.1.0`), target `main`, write
   the notes (or leave them empty to have them generated) and **Publish release**.
3. Publishing starts `.github/workflows/release.yml` (`on: release: published`). It never creates a release, it fills
   the one you published:
   - checks the tag format and that the commit is on `main`;
   - runs the backend tests on SQLite and PostgreSQL, the frontend lint, typecheck, unit tests and build, and the
     dependency audit (the same checks as [CI](#continuous-integration)); the SQLite run measures code coverage and draws the README badges;
   - builds the image for amd64 and arm64 on native runners, smoke-tests each one (UI, setup endpoint, tools), scans it
     with Trivy (a CRITICAL finding with a fix stops the release; HIGH ones are listed on the summary page) and pushes
     it by digest, with its SBOM and build provenance;
   - once everything passed, tags the multi-arch image `X.Y.Z`, `X.Y` and `latest` (a pre-release gets `X.Y.Z` only),
     then signs it with cosign and attests it ([verify an image](#verify-an-image));
   - updates the release: your title and notes stay (generated notes when empty), the `docker pull` section is added
     once, **the tag** decides pre-release / latest (`-rc.1`, `-dev.2` → pre-release, whatever was ticked), and the
     coverage summary is attached as `coverage-X.Y.Z.txt`, the attestation as `timeops-X.Y.Z.sigstore.json` and
     its provenance as `timeops-X.Y.Z.intoto.jsonl`, and the README coverage badges are published.

Pushing a tag with git publishes nothing; only a published release does. Saving a draft does not start the workflow.

If a step fails, no image tag is published (the per-architecture digests pushed before the tests finished stay
untagged), but the release you published stays visible. Either fix the cause and **Re-run failed jobs** (same commit),
or delete the release and its tag and publish a new one.

**No repository secrets.** The workflow pushes to `ghcr.io` with the `GITHUB_TOKEN` GitHub gives every run; only the two
jobs that push hold `packages: write`. Signing needs no key either: the job `manifest` alone holds `id-token: write`,
and Sigstore's certificate names the workflow and the tag.

**After the first release, make the image public.** GitHub creates a new package as private, so `docker pull` and
`install.sh` fail for everyone else. Once: the account's **Packages** → `timeops` → **Package settings** → **Change
visibility** → **Public**. Check it from a machine that is not logged in to `ghcr.io`:
`docker pull ghcr.io/time-forge/timeops:<version>`. A public package cannot be made private again.

## Updating the pinned helm

The image installs helm `HELM_VERSION` and checks it against `HELM_SHA256_AMD64` / `HELM_SHA256_ARM64` in the
Dockerfile. To move to a new version, take both values from `https://get.helm.sh/helm-<version>-<os>-<arch>.tar.gz.sha256sum`,
and keep the `helm-cli` provisioning profile's default version in step.
