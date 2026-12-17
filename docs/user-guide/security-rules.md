# Security rules

A **rate limit rule** limits how many requests one client may send to TimeOps in a period. Rules protect TimeOps itself;
requests to the applications you deploy do not pass through TimeOps and are not limited.

Open **Settings → Security**. Only system admins see this tab, and the rules apply to the whole installation. The card above the
rules is about signing in: [require two-factor authentication](two-factor.md#require-it).

## The sign-in rule

**Sign-in attempts** comes with TimeOps (badge **System**): one client may try to sign in 20 times per minute. You can change its
name, number, period and action, or switch it off. You cannot delete it or change which requests it counts. Without it, only the
lockout per account protects the sign-in.

## Create a rule

1. Press **Create rule** and enter a name. The log uses it.
2. **When incoming requests match…**: pick a field, an operator and a value.
   - **Path**: the part after the host name, such as `/api/v1/auth/tokens`.
     - *equals* / *does not equal*: exactly this path. *is in* / *is not in*: the same for several paths, separated by commas.
     - *starts with* / *does not start with*: this path and everything below it. `/api/v1/auth` covers `/api/v1/auth/login`,
       not `/api/v1/authors`.
     - *wildcard*: `*` stands for one whole part between two slashes. `/api/v1/workspaces/*/builds` covers the builds of every
       workspace. At the end it covers the path before it and everything below: `/api/*` is *starts with* `/api`. Part of a name (`/bui*`) is not possible.
   - **Method**: `GET`, `POST`, …
   - **Client IP**: an address (`203.0.113.7`) or a network (`10.0.0.0/8`).
   - **And** adds a condition that must match too; **Or** starts another group. Preview shows the result in words.
3. **When the rate exceeds…**: the number of requests (5 to 10,000) and the period (a number
   and a unit, 10 seconds to 1 hour). Each client IP address
   is counted on its own; an IPv6 client counts as its /64 network.
4. **Then take action…**
   - **Log only**: nobody is refused; TimeOps writes one line per client and period to its log when the limit is passed.
   - **Block now**: requests over the limit get "Too many requests" (429) until the period ends. The log gets the same line.
5. Press **Create rule**. It applies at once.

Start with **Log only**, read the log for a day, then edit the rule and choose **Block now**.

You can have 50 rules of your own. People behind one office network or VPN often share one IP address: choose a number that
fits all of them together.

## Switch off, change, delete

- The switch in the list turns a rule off and on again.
- Click the name to change it.
- **⋮ → Delete** removes it for good; type its name to confirm.

## When something goes wrong

- **"This rule also counts the pages of TimeOps"**: opening one page sends many requests. Use a high number, or a narrower path.
- **"The data was changed by another request"**: another admin saved the rule while you edited it. Reload the page and make
  your change again.
- **"Security rules are ignored"**: TimeOps was started with `Security__RulesEnabled=false`. Remove the setting and restart.
- **Everyone gets "Too many requests"**: [Locked out by a security rule](security-rules-lockout.md).
