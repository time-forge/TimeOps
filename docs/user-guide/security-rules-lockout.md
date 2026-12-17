# Locked out by a security rule

A [security rule](security-rules.md) that is too strict (for example 5 requests per hour on `/`) makes TimeOps answer **"Too many requests from your
network"** to everyone, the page where you would change the rule included. Switch the rules off on the machine that runs
TimeOps.

| Where TimeOps runs | Command |
|---|---|
| Docker | `docker exec timeops ./TimeOps.Api disable-security-rules` |
| Kubernetes | `kubectl -n timeops exec deploy/timeops -- ./TimeOps.Api disable-security-rules` |
| From the source code (`backend/`) | `dotnet run --project Src/TimeOps.Api -- disable-security-rules` |

It prints the rules it switched off. TimeOps may keep running: it follows within 30 seconds. Nothing is deleted; correct the rule,
then switch it on again. The sign-in limit (20 attempts per minute) is a system rule and stays on.

## When the command does not help

Start TimeOps with the setting `Security__RulesEnabled=false`. It then ignores every rule you created and uses the sign-in limit
with its default numbers, also when you had changed it to something too strict. Remove the setting and restart once the
rules are right.

Waiting also works: a client may continue after the rule's period, at most one hour.
