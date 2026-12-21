# Pipelines

A **pipeline** builds one or more Docker images with one click, gives them all the same version tag and, if you want,
deploys them to your Docker applications. Use it when a product is made of several images (an API and a website, for
example), or when you build and deploy the same thing again and again.

Open **Build → Pipelines**.

> A pipeline changes an application only when it has a **deploy** step. Without one it only builds: your applications keep
> running the version they have.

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
| `steps` | What to do, from top to bottom: `type: build` or `type: deploy`. `source` can be left out when there is only one |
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

## Deploy the new version

A deploy step writes the tag to a [variable](variables.md) and then applies your applications. Three things to do:

1. Create the variable, with the tag that runs now as its value.
2. In the Docker application, write the tag as a variable, and attach the variable's group to the application:

   ```yaml
   services:
     api:
       image: shop/api:${{ vars.SHOP_TAG }}
   ```

3. In the pipeline, add the step after the builds:

   ```yaml
       - name: Deploy
         type: deploy
         with:
           variable: { group: default, name: SHOP_TAG }
           apps: [api, web]
   ```

| Key | Meaning |
|---|---|
| `with.apps` | The Docker applications to apply, one after the other. They must be on the pipeline's `dockerHost` |
| `with.variable` | The variable that gets the tag, by group and name. Left out = the applications are only applied again |

- An apply uses the application **as it is saved now**: changes you saved but did not apply yet go live too.
- If an application fails, the step stops there. Applications already applied keep the new version, and the run says which.
- **Protected environment?** You type its name when you start the run, as for an apply by hand.
- Several deploy steps are fine, for example staging first, then production, each with a variable group of its own.

**Only deploy, no build?** Leave out `sources` and the build steps. The tag may then be a fixed one (`tag: 2.5.0`).

## Go back to an earlier version

Open an earlier run that succeeded and click **Deploy this version**. A new run writes that run's tag to the variable and
applies the same applications. Nothing is built.

- Only the version goes back. The rest of the application is applied as it is saved now, and databases are not changed.
- The images must still be on the host, which keeps the 3 newest of each name. If one is gone, the apply fails and names it.

## Run it

Click **Run**. The run's page shows the steps on the left and the live log of the step in progress on the right; click a
step to read its log.

- TimeOps notes the newest commit of every repository **before** the first build. A push during the run waits for the next run.
- If a step fails, the run stops and the steps after it are skipped. Images already built stay on the host.
- A host builds one image at a time, and applies one application at a time. If it is busy, the step waits (a build up to 30 minutes).
- **Cancel run** stops the build or deploy in progress. What was already deployed stays. **Run again** starts a new run, with a new number and the newest commits.
- If TimeOps restarts during a run, the run ends as *interrupted*. Run it again.

A pipeline runs once at a time. Changing the file during a run does not change that run.

## Old images

As for any [build](builds.md#old-images), a host keeps the 3 newest images of each name, and those a container uses.

## Delete a pipeline

The delete button in the list removes the pipeline and the history of its runs. The builds and deploys, their logs and the images stay.

## Who may do this

| Permission | Allows |
|---|---|
| **Edit pipelines** | Create, change and delete pipelines |
| **Run builds** | Run a pipeline and cancel a run |
| **Deploy** | Also needed when the pipeline has a deploy step, and for **Deploy this version** |
| **Edit variables** | Also needed when a deploy step sets a variable |
| **Deploy to protected environments** | Also needed when an application is in a protected environment |
