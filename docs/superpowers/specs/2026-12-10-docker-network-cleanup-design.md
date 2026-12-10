# Docker host networks: unused networks, delete, address pool use

Status: built (2026-12-10). Builds on `2026-12-10-docker-container-detail-and-networks-design.md` (read-only Networks
page) and the address-pool failure (`DockerFailure.AddressPoolsExhausted`, docker provisioning profile `address_pool`).

## Problem

Networks pile up on a Docker host: a compose run that failed half-way, a container deleted from the host pages, an app
removed by hand. Each bridge network takes a subnet from the daemon's address pools; with Docker's built-in pools a host
runs out after about 30 networks, and then every `compose up` fails ("all predefined address pools have been fully
subnetted"). The Networks page shows the networks but cannot say which are unused nor remove them, and nothing warns
before the pools run out.

## Goals

- Mark each **unused** network: no container attached, **running or stopped** (a stopped container's network is still
  needed to start it again).
- Delete one network, or **remove every unused network** at once, from the Networks page.
- Show how much of the address pools is used, and warn before they run out.

## Non-goals

- Creating networks, connecting / disconnecting containers.
- Scheduled cleanup (a later spec, with images and build cache).
- Changing the daemon's pools from this page (the docker provisioning profile's `address_pool` input does that).

## Anti-goals

- Deleting a network a stopped container still needs, or TimeOps' own `timeops-network`.
- Racing an app run: compose creates a project's network before its containers; a cleanup in between breaks the run.

## Approaches

| Option | What | Trade-off |
|---|---|---|
| Daemon prune (`POST /networks/prune` with a label filter) | One call | Docker decides "unused"; whether a stopped container protects its network is not something TimeOps controls, and the result cannot be shown before it runs |
| **TimeOps decides, deletes one by one (picked)** | The list's own "unused" (no container, running or stopped), protected networks left out, then `DELETE /networks/{id}` per network | A few more calls; what the page shows as Unused is exactly what is removed |

## Design

### Rules

- **Unused** = no container attached (the container list includes stopped containers), and not protected.
- **Protected** (never deleted, no Delete action): Docker's built-in networks (`bridge`, `host`, `none`, also refused by
  Docker) and networks with TimeOps' owner label (`timeops-network`). 409 `DOCKER_NETWORK_PROTECTED`.
- **Deletable**: any unused network that is not protected, whoever owns it. The confirmation says what happens: an app's
  compose network is created again by its next apply; another compose project's by its next `up`.
- A network with containers attached is refused (409 `DOCKER_NETWORK_IN_USE`, naming them); Docker's own refusal
  ("active endpoints") maps to the same error.
- **Not while an app run is active on the host** (queued or running): 409 `DOCKER_APP_HOST_BUSY` (existing error, the
  run named), for both delete and remove-unused.
- Each deleted network is audited (`docker.network.delete`, target `DockerNetwork/{hostId}/{name}`, details: id,
  project); remove-unused audits each network it deleted.

### Api

| Method | Route | Result |
|---|---|---|
| GET | `…/docker-hosts/{hostId}/networks` | adds `unused`, `protected` per network and `addressPools` (below) |
| DELETE | `…/docker-hosts/{hostId}/networks/{id}` | 204 · 400 bad id · 404 · 409 protected / in use / host busy · 502 |
| POST | `…/docker-hosts/{hostId}/networks/prune` | `{ deleted: [names] }` (empty when none) · 409 host busy · 502 |

Networks are addressed by **id** (like images): a name can be reused by a new network; the id cannot. Ids are validated
(hex, 12–64 characters); a shorter id matches the network whose id starts with it, as Docker does.

Remove-unused reads the list again on the server and deletes what is unused at that moment (not what the page showed);
a network that became used or vanished in between is skipped, not an error.

### Address pool use

`addressPools`: `{ configured: bool, subnets: int, used: int }`:

- Pools from the daemon's info (`DefaultAddressPools`). None configured = Docker's built-in pools (`172.17.0.0/12` split
  into /16, `192.168.0.0/16` split into /20: 31 subnets), `configured: false`.
- `subnets` = how many networks the pools can hold; `used` = networks whose subnet lies inside a pool.
- Page: a line under the header, "Address pools: 12 of 31 subnets used". From 80 % a warning banner: what happens when
  they run out, "Remove unused networks", and, when `configured` is false, that the docker provisioning profile's
  `address_pool` input gives the host 256 subnets.
- Daemon info unreadable → `addressPools` null, the line is hidden (never blocks the list).

### Page

- Column **Containers**: "Unused" badge (muted) instead of "None" for an unused, deletable network; protected networks
  show "Protected" in the row menu note.
- Row menu: **Delete** (destructive, type-to-confirm with the name; disabled with the reason when protected or in use).
- Header: **Remove unused networks (N)** (disabled at 0; confirm lists the names; toast "Removed N networks").
- Owner filter like Containers (All / Unused / Docker apps / System / Not TimeOps').

## Tests

Unused / protected / in-use flags; delete: success + audit, protected, in use (by our list, and Docker's "active
endpoints"), host busy, unknown id, bad id, other workspace; prune: deletes only unused non-protected, audits each,
host busy, nothing to delete; address pools: built-in, configured, info unreadable.

## Left to the builder

Exact banner wording and placement; the network id validator's place (next to `ImageRef`).
