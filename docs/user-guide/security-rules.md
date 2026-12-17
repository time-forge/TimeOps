# Security rules

Rules decide which requests TimeOps accepts. There are two kinds:

- A **custom rule** blocks every request that matches it, for example everyone outside your office and VPN.
- A **rate limit rule** limits how many requests one client may send in a period.

Rules protect TimeOps itself. Requests to the applications you deploy do not pass through TimeOps: no rule blocks or limits
them.

Open **Settings → Security**. Only system admins see this tab, and the rules apply to the whole installation. The card above the
rules is about signing in: [require two-factor authentication](two-factor.md#require-it).

## Let in only your addresses

1. Under **Custom rules**, press **Create rule** and enter a name, such as `Office and VPN`.
2. Pick **Client IP**, **is not in**, and enter every address that may come in, separated by commas: `203.0.113.7, 10.8.0.0/24`.
   An address (`203.0.113.7`) is one client or office; a network (`10.8.0.0/24`) is a range. **Your address now** under
   the value is the one TimeOps sees for you: it must be in the list.
3. Leave **Log only** and press **Create rule**. Nobody is blocked yet.
4. Work for a day, then read the log of TimeOps (`docker logs timeops`): it names the rule and the address of each client it
   would have blocked. Add the ones you know to the list.
5. Click the rule, choose **Block now** and press **Save**. It applies at once.

Everyone else now gets "TimeOps does not accept this request from your network" (403), on every page, at sign-in and for AI
agents.

- **One list is one rule.** Put all addresses into it. Two rules, "not in A" and "not in B", block A and B both.
- **AI agents from anywhere**: press **And** and add **Path**, **does not start with**, `/mcp`. Agents that run in the cloud
  do not come from your office.
- **Your address can change**, at home and on mobile connections nearly always. Use a VPN or a fixed address. If you are out:
  [Locked out by a security rule](security-rules-lockout.md).

## Block an address

Create a custom rule with **Client IP**, **is in** and the address or network, then **Block now**. With **And** and a **Path** it
blocks them there only.

## Limit how often a client may call

Example: each client may send 60 requests per minute to the address AI agents use, `/mcp`.

1. Under **Rate limit rules**, press **Create rule** and enter a name, such as `AI agents`.
2. Pick **Path**, **starts with**, and enter `/mcp`.
3. Under **When the rate exceeds…**, enter `60` requests and a period of `1` minute.
4. Leave **Log only** and press **Create rule**. Nobody is limited yet.
5. Work for a day, then read the log of TimeOps (`docker logs timeops`): it names the rule and the address of each client that
   went over the limit. If clients you know are there, raise the number.
6. Click the rule, choose **Block now** and press **Save**. It applies at once.

A client over the limit now gets "Too many requests" (429) until the period ends. Other clients go on as before.

- **The number is per address, not per person.** An office or VPN often shares one address, and so can agents that run in
  the cloud: 10 people who need 20 requests each need a limit of at least 200.
- **Keep the path narrow.** `/` or `/api` also counts the pages of TimeOps, and opening one page sends many requests.
- **The sign-in has its limit already**: [the sign-in rule](#the-sign-in-rule).

## What TimeOps sees as the client's address

Check **Your address now** in the form of a custom rule before you block anyone.

- It is your own public address, or your address in the VPN: rules by address work.
- It is the address of a proxy (often `172.…` or `10.…`): all clients look the same to TimeOps. Tell TimeOps which proxy to
  trust: [Behind a proxy](../releases.md#behind-a-proxy).
- It is an address of your CDN: rules by address do not work behind a CDN in front of the proxy TimeOps installs. Turn the
  CDN's proxy off for the domain of TimeOps.

As long as port 8080 is open, TimeOps can also be reached without the proxy. The rules apply there too, but
[close the port](server/install.md#close-the-port) anyway.

## The sign-in rule

**Sign-in attempts** comes with TimeOps (badge **System**): one client may try to sign in 20 times per minute. You can change its
name, number, period and action, or switch it off. You cannot delete it or change which requests it counts. Without it, only the
lockout per account protects the sign-in.

## All parts of a rule

1. Press **Create rule** on the card of the kind you want and enter a name. The log uses it.
2. **When incoming requests match…**: pick a field, an operator and a value.
   - **Path**: the part after the host name, such as `/api/v1/auth/tokens`.
     - *equals* / *does not equal*: exactly this path. *is in* / *is not in*: the same for several paths, separated by commas.
     - *starts with* / *does not start with*: this path and everything below it. `/api/v1/auth` covers `/api/v1/auth/login`,
       not `/api/v1/authors`.
     - *wildcard*: `*` stands for one whole part between two slashes. `/api/v1/workspaces/*/builds` covers the builds of every
       workspace. At the end it covers the path before it and everything below: `/api/*` is *starts with* `/api`. Part of a name (`/bui*`) is not possible.
   - **Method**: `GET`, `POST`, …
   - **Client IP** (custom rules only): addresses (`203.0.113.7`) and networks (`10.0.0.0/8`), IPv4 or IPv6.
   - **And** adds a condition that must match too; **Or** starts another group. Preview shows the result in words.
3. **When the rate exceeds…** (rate limit rules only): the number of requests (5 to 10,000) and the period (a number
   and a unit, 10 seconds to 1 hour). Each client IP address
   is counted on its own; an IPv6 client counts as its /64 network.
4. **Then take action…**
   - **Log only**: nobody is refused; TimeOps writes a line to its log when a client matches a custom rule (at most one per
     minute) or passes a limit (one per period).
   - **Block now**: a custom rule refuses the request (403); a rate limit answers "Too many requests" (429) until the period
     ends. The log gets the same line.
5. **Status**: whether the rule applies.
6. Press **Create rule**. It applies at once. Terminals and live logs that are open already stay open until they close.

Start with **Log only**, read the log for a day, then edit the rule and choose **Block now**.

You can have 50 rules of each kind. The order does not matter: a request passes only when no rule refuses it. For a rate limit,
people behind one office network or VPN often share one IP address: choose a number that
fits all of them together.

## Switch off, change, delete

- The switch in the list turns a rule off and on again.
- Click the name to change it.
- **⋮ → Delete** removes it for good; type its name to confirm.

## When something goes wrong

- **"This rule would block you"**: the rule matches your own address, so you could not change it back. Add the address the
  message names to the list, or save the rule as Log only.
- **"A rate limit counts every client on its own"**: a rate limit rule you saved earlier has a Client IP. It goes on working, but
  every change is refused, its switch included, until you edit it and remove the condition. You can also delete it. To block or
  allow addresses, create a custom rule.
- **"This rule also counts the pages of TimeOps"**: opening one page sends many requests. Use a high number, or a narrower path.
- **"The data was changed by another request"**: another admin saved the rule while you edited it. Reload the page and make
  your change again.
- **"Security rules are ignored"**: TimeOps was started with `Security__RulesEnabled=false`. Remove the setting and restart.
- **Everyone gets "Too many requests", or you are blocked yourself**: [Locked out by a security rule](security-rules-lockout.md).
