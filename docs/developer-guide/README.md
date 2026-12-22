# TimeOps developer guide

For people who change the code of TimeOps. To use TimeOps, read the [user guide](../user-guide/README.md); to report a
problem or send a change, start with [CONTRIBUTING.md](../../CONTRIBUTING.md).

## Start here

1. [Setup](setup.md): requirements, run the backend and the frontend on your machine
2. [Architecture](architecture.md): the projects, the layers, what may depend on what
3. [Conventions](conventions.md): how backend, database, runs and frontend code is written
4. [Secure coding](secure-coding.md): handling values that come from outside
5. [Testing](testing.md): run the tests, write new ones, coverage

## How the parts work

| Topic | Document |
|---|---|
| Provisioning servers over SSH, profile format | [provisioning.md](../provisioning.md) |
| Deploying to Kubernetes | [kubernetes.md](../kubernetes.md) |
| Application delivery: what exists and what is planned | [application-delivery.md](../application-delivery.md) |
| Domains and the Traefik proxy on Docker hosts | [proxy.md](../proxy.md), [docker-route-sync.md](../docker-route-sync.md) |
| Background work after a change | [outbox.md](../outbox.md) |
| Database schema | [database.md](../database.md) |
| HTTP API, one file per area | [api/](../api/) |
| MCP server for AI agents | [mcp.md](../mcp.md) |
| UI layout, components and design tokens | [ui.md](../ui.md) |
| Security plan | [security.md](../security.md) |
| Threat model, trust boundaries, why the design holds | [assurance-case.md](../assurance-case.md) |
| Container image, CI and releases | [releases.md](../releases.md) |
| What is built and what comes next | [roadmap.md](../roadmap.md) |
