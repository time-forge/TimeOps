# Releases and the container image

TimeOps ships as **one container image**: the Api with the React UI embedded (`deploy/docker/Dockerfile`), published to
Docker Hub as `ghcr.io/time-forge/timeops` for `linux/amd64` and `linux/arm64`.

## Run the image

```bash
openssl rand -base64 32 > timeops-master.key    # once: the master key (see below)
docker run -d --name timeops -p 8080:8080 -v timeops-data:/data \
  -e Encryption__MasterKey="$(cat timeops-master.key)" ghcr.io/time-forge/timeops:latest
```

Open `http://localhost:8080`: the first visit creates the first `system admin`.

**The master key is required.** TimeOps encrypts every stored secret, and the keys that do it are kept in the database
encrypted with this master key. Without it the container does not start (the log says what to set); with another one
it refuses the database. Keep `timeops-master.key` in a password manager, **apart from the data and its backups**: a
backup is only readable with it.

The variable is the quick start; it shows in `docker inspect` and in the host's process list. On a server, mount the
key as a read-only file instead (it must be readable by the image's user, uid 1654):

```bash
sudo install -o 1654 -m 0400 timeops-master.key /etc/timeops/master.key
docker run -d --name timeops -p 8080:8080 -v timeops-data:/data \
  -v /etc/timeops/master.key:/run/secrets/master.key:ro \
  -e Encryption__MasterKeyFile=/run/secrets/master.key ghcr.io/time-forge/timeops:latest
```

(Kubernetes: a Secret mounted the same way, see below.)

| | |
|---|---|
| Port | `8080` (HTTP) |
| Data | `/data`: the SQLite database `timeops.db` (with the key ring, encrypted with the master key) and the Git cache `sources/`. Mount a volume; back it up as [the backup guide](user-guide/backup.md) says |
| Master key | **Required**: `-e Encryption__MasterKey=<openssl rand -base64 32>` or `-e Encryption__MasterKeyFile=<file>`. Never in the database; keep a copy apart from it |
| User | `app` (uid 1654), not root |
| Tools in the image | `helm` (pinned, checksum checked), `git`, `sqlite3` (online backups: `docker exec timeops sqlite3 /data/timeops.db "VACUUM INTO '/data/backup.db'"`) |
| PostgreSQL | `-e Database__Provider=postgres -e ConnectionStrings__TimeOps="Host=…;Database=timeops;Username=…;Password=…"` |
| Behind a TLS proxy | `-e ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, so the sign-in cookie is marked `Secure` |

With SQLite, run **one** container per database (a Kubernetes Deployment with `strategy: Recreate`); more replicas need
PostgreSQL.

## Run on Kubernetes

`deploy/k8s/timeops.yaml` installs TimeOps with `kubectl` (a Helm chart comes later): namespace `timeops`, a 10Gi
volume for `/data`, one pod (`Recreate`), a Service on port 8080, and a commented-out Ingress.

```bash
kubectl create namespace timeops
openssl rand -base64 32 > timeops-master.key     # once; into a password manager, apart from the backups
kubectl -n timeops create secret generic timeops-master-key --from-file=master.key=timeops-master.key
kubectl apply -f deploy/k8s/timeops.yaml
kubectl -n timeops rollout status deploy/timeops
kubectl -n timeops port-forward svc/timeops 8080:8080
```

The Secret `timeops-master-key` is mounted read-only and read through `Encryption__MasterKeyFile`; it is created by
hand so the key never sits in the manifest or in Git. Delete `timeops-master.key` from the machine once it is stored
safely.

1. Open `http://localhost:8080` and create the first admin **through the port forward**. Until an admin exists, anyone
   who opens the page becomes the system admin: never expose TimeOps before this step.
2. Expose it: uncomment the Ingress, set the host, apply again. Behind Traefik and Cloudflare Tunnel no TLS section is
   needed (`ASPNETCORE_FORWARDEDHEADERS_ENABLED` is already on).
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

Versions up to **0.1.0-dev.3** kept TimeOps' encryption keys in the database unencrypted; the next release requires a
master key. The upgrade keeps everything: on its first start with a master key, the new version encrypts the existing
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
   kubectl -n timeops create secret generic timeops-master-key --from-file=master.key=timeops-master.key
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

## Build it locally

```bash
docker build -f deploy/docker/Dockerfile -t timeops .
docker run --rm -p 8080:8080 -v timeops-data:/data -e Encryption__MasterKey="$(cat timeops-master.key)" timeops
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
2. On GitHub: **Releases → Draft a new release**. Choose a tag → type the new tag (`v0.1.0`), target `main`, write
   the notes (or leave them empty to have them generated) and **Publish release**.
3. Publishing starts `.github/workflows/release.yml` (`on: release: published`). It never creates a release, it fills
   the one you published:
   - checks the tag format and that the commit is on `main`;
   - runs the backend tests on SQLite and PostgreSQL, and the frontend lint and typecheck;
   - builds the image for amd64 and arm64 on native runners, smoke-tests each one (UI, setup endpoint, tools) and pushes
     it by digest;
   - once everything passed, tags the multi-arch image `X.Y.Z`, `X.Y` and `latest` (a pre-release gets `X.Y.Z` only);
   - updates the release: your title and notes stay (generated notes when empty), the `docker pull` section is added
     once, and **the tag** decides pre-release / latest (`-rc.1`, `-dev.2` → pre-release, whatever was ticked).

Pushing a tag with git publishes nothing; only a published release does. Saving a draft does not start the workflow.

If a step fails, no image tag is published (the per-architecture digests pushed before the tests finished stay
untagged), but the release you published stays visible. Either fix the cause and **Re-run failed jobs** (same commit),
or delete the release and its tag and publish a new one.

**Repository secrets** (Settings → Secrets and variables → Actions): `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN` (a
Docker Hub personal access token with Read & Write on `ghcr.io/time-forge/timeops`).

## Updating the pinned helm

The image installs helm `HELM_VERSION` and checks it against `HELM_SHA256_AMD64` / `HELM_SHA256_ARM64` in the
Dockerfile. To move to a new version, take both values from `https://get.helm.sh/helm-<version>-linux-<arch>.tar.gz.sha256sum`,
and keep the `helm-cli` provisioning profile's default version in step.
