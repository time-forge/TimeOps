# Pipelines

A **pipeline** builds one or more Docker images with one click and gives them all the same version tag. Use it when an
application is made of several images (an API and a website, for example), or when you build the same image again and again.

Open **Build → Pipelines**.

> A pipeline builds images; it does not deploy them yet. To run a new version, put its tag in your Docker app and apply
> it. With a [variable](variables.md) for the tag, you change it in one place: `image: shop/api:${{ vars.SHOP_TAG }}`.

## Before you start

- Connect the [repositories](repositories.md) to build. Each needs a Dockerfile.
- Add the Docker host that will build and keep the images: the one that runs your application.

## Create a pipeline

1. Click **New pipeline**. The editor opens with an example.
2. Change the names to yours:

   ```yaml
   apiVersion: timeops/v1
   kind: Pipeline
   metadata:
     name: shop
   spec:
     dockerHost: server-1            # the host's name in TimeOps
     tag: 1.4.${{ run.number }}
     sources:
       api: { repository: shop-api, branch: main }
       web: { repository: shop-web }
     steps:
       - name: Build api
         type: build
         source: api
         with: { image: shop/api }
       - name: Build web
         type: build
         source: web
         with: { image: shop/web }
   ```

3. Save. A mistake is shown with its line.

| Key | Meaning |
|---|---|
| `dockerHost` | The Docker host that builds and keeps the images |
| `tag` | The version of every image. `${{ run.number }}` is the number of the run: 1, 2, 3… It must be in the tag, so a version is never overwritten. Left out = only the number |
| `sources` | The repositories, each under a short name you choose. `branch` left out = the repository's default branch |
| `steps` | What to build, from top to bottom. `source` can be left out when there is only one |
| `with.image` | The image's name, without a tag |
| `with.context` | The folder sent to the builder. Left out = the root of the repository |
| `with.dockerfile` | The Dockerfile, relative to `context`. Left out = `Dockerfile` |

**Several apps in one repository?** List the repository once and give each step its own `context`:

```yaml
  sources:
    shop: { repository: shop }
  steps:
    - { name: Build api, type: build, with: { context: src/api, image: shop/api } }
    - { name: Build web, type: build, with: { context: src/web, image: shop/web } }
```

## Run it

Click **Run**. The run's page shows the steps on the left and the live log of the step in progress on the right; click a
step to read its log.

- TimeOps notes the newest commit of every repository **before** the first build. A push during the run waits for the next run.
- If a step fails, the run stops and the steps after it are skipped. Images already built stay on the host.
- A host builds one image at a time. If it is busy, the step waits, up to 30 minutes.
- **Cancel run** stops the build in progress. **Run again** starts a new run, with a new number and the newest commits.
- If TimeOps restarts during a run, the run ends as *interrupted*. Run it again.

A pipeline runs once at a time. Changing the file during a run does not change that run.

## Old images

As for any [build](builds.md#old-images), a host keeps the 3 newest images of each name, and those a container uses.

## Delete a pipeline

The delete button in the list removes the pipeline and the history of its runs. The builds, their logs and the images stay.

## Who may do this

| Permission | Allows |
|---|---|
| **Edit pipelines** | Create, change and delete pipelines |
| **Run builds** | Run a pipeline and cancel a run |
