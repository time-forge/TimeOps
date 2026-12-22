# Security policy

TimeOps signs in to other people's servers and clusters and holds their keys and secrets, so security reports get
priority over other work. Thank you for reporting problems responsibly.

## Supported versions

TimeOps is before 1.0. Security fixes go into the latest release and `main`; older releases are not patched. Upgrade
to the latest release before reporting, if you can.

| Version | Supported |
|---|---|
| Latest release, `main` | ✅ |
| Older releases | ❌ |

## Reporting a vulnerability

**Do not open a public issue, discussion or pull request for a security problem.**

Report it privately through GitHub: open the repository's **Security** tab and choose **Report a vulnerability**
(https://github.com/time-forge/TimeOps/security/advisories/new). Only the maintainers see the report.

Please include:

- the TimeOps version or commit, and how it runs (container image, Kubernetes, operating system);
- the affected part (API, UI, MCP endpoint, provisioning over SSH, Kubernetes or Docker deploys) and the
  configuration that matters;
- steps or a small script to reproduce, and what an attacker gains;
- whether the problem is already known to others or public.

Never include real credentials, keys or other people's data. Test against your own installation and your own
servers only.

## What happens next

- We acknowledge the report within **7 days**.
- We confirm or reject it, and agree on a severity with you, as soon as we can reproduce it.
- We fix confirmed problems in private, release the fix, and then publish a GitHub security advisory (with a CVE when
  it applies). We aim to release a fix within **90 days** of the report; we tell you if it takes longer.
- You are credited in the advisory, unless you prefer not to be.

Please keep the problem private until the advisory is published, or until 90 days have passed, whichever comes first.

## Scope

In scope: anything that lets someone read, change or run more than their account, role and workspace allow. For
example:

- signing in without valid credentials or a second factor, or using an access token beyond its scopes and workspaces;
- reading or changing another workspace's servers, clusters, applications, secrets or runs;
- getting SSH keys, sudo passwords, kubeconfigs, workspace secrets, access tokens or the master key out of TimeOps:
  in responses, logs, run output, error messages or stored files;
- making TimeOps run a command, read or write a file, or connect to an address it should not (command, argument,
  template or path injection; requests to internal or cloud metadata addresses);
- running script in another user's browser (XSS) or making their browser change something (CSRF);
- a single request that crashes TimeOps or makes it use far more memory or time than the request's size.

Out of scope:

- deployments that ignore the documented setup (`docs/releases.md`), such as port 8080 on a public address without a
  TLS proxy, or the master key stored next to the database;
- what a system admin or workspace admin can do by design, such as running a provisioning profile on their own servers
  or opening a terminal on them;
- denial of service through request volume alone (the sign-in and MCP limits are documented; put a proxy in front for
  the rest);
- missing hardening headers or best practices without a concrete attack;
- vulnerabilities in dependencies that TimeOps does not use in an exploitable way (report those upstream).

The security plan and what is already in place: `docs/security.md`. What TimeOps protects, the threat model and the
trust boundaries: `docs/assurance-case.md`.
