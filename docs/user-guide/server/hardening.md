# Run TimeOps securely

TimeOps holds the keys to your servers and clusters. Whoever controls it controls them. After the
[install](install.md), go through this list once, top to bottom. Each step links to the page with the details.

## Checklist

1. **HTTPS on a domain.** Until then, TimeOps is plain HTTP on `http://<server-ip>:8080`, and passwords and cookies
   cross the network unencrypted. Add the domain before you store real credentials:
   [TimeOps on a domain](../docker-apps.md#timeops-on-a-domain).
2. **Close port 8080** in your provider's firewall once the domain works: [Close the port](install.md#close-the-port).
   Keep SSH open: it is your way back in (see [When something goes wrong](#when-something-goes-wrong)).
3. **Give TimeOps a hostname of its own** (`timeops.example.com`), used by nothing else. Do not serve an application
   you deploy on the same hostname, under a path: its pages would run in TimeOps' origin, next to your session.
4. **Require two-factor authentication**, at least for system admins:
   [Require it](../two-factor.md#require-it). Set it up on your own account first.
5. **Let in only the networks you use** (office, VPN) with a [security rule](../security-rules.md). Try it with
   **Log only** first, so a mistake does not lock you out.
6. **Keep MCP off unless an AI agent needs it.** It is off by default (`Mcp:Enabled = false`: `/mcp` does not exist).
   When you turn it on, give each agent its own [access token](../access-tokens.md) with few scopes and a short expiry,
   and allow `/mcp` only from where your agents run (a security rule on the path `/mcp`).
7. **Keep the master key apart from the data.** The database alone decrypts nothing; together with the key it does.
   Never store the key next to a backup, and [encrypt the backups](../backup.md#encrypt-the-backup).
8. **Back up**, and try a restore once: [Back up the TimeOps database](../backup.md).
9. **Check the image before you install or update** it: every release is signed
   ([verify an image](../../releases.md#verify-an-image)).
10. **Stay up to date.** Watch the repository's releases on GitHub (**Watch → Custom → Releases**) and
    [update](update.md) when a release fixes a security issue. Report a vulnerability as
    [SECURITY.md](../../../SECURITY.md) says, never in a public issue.

Behind a CDN or your own proxy, TimeOps must know which proxies it may believe about the client's address, or security
rules see the proxy instead of the client: [Behind a proxy](../../releases.md#behind-a-proxy). `install.sh` sets this up
for the proxy it installs.

## When something goes wrong

Every way back in starts on the machine that runs TimeOps, so keep SSH (or your provider's console) working.

| Problem | Way back in |
|---|---|
| The domain does not open (DNS, certificate, proxy) | An SSH tunnel to the port, then `http://localhost:8080`: [Close the port](install.md#close-the-port) |
| A security rule blocks you | `disable-security-rules` on the machine: [Locked out by a security rule](../security-rules-lockout.md) |
| A forgotten password, a lost phone, a locked account | `reset-password` on the machine (it also turns two-factor off): [Reset a password](../reset-password.md) |
| SSH itself does not answer (firewall, SSH config) | Your provider's web console (VNC / serial console) logs you in without the network |
| The server is lost | A new server, the backup and the master key: [Move to another server](../../releases.md#move-to-another-server) |

Without the master key, a backup cannot be decrypted: no command and no support request can recover it.
