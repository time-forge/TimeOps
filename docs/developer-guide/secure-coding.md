# Secure coding

TimeOps holds the keys to other people's servers. Before you write code that takes a value from outside, ask: **who can
set it, where does it end up, and what would that place do with a hostile one?** Outside means requests, uploads, Git
repositories, charts, answers from servers and clusters, logs and webhooks.

Found a hole in the existing code? Do not open an issue: see [SECURITY.md](../../SECURITY.md).

## Check in three places

| Place | Why |
|---|---|
| The form | A quick message for the user. It protects nothing: anyone can call the Api directly |
| The Api validator | Refuses the request with 400 and the name of the field |
| The engine that uses the value | The real barrier, on every use, so values saved earlier are covered too |

Say what is allowed, not what is forbidden. Refuse a bad value; do not try to repair it. In .NET, end a validating regular
expression with `\z`, because `$` also accepts a newline at the end.

## Rules

- **SQL:** EF Core queries, or `FromSql` with an interpolated string. Never build SQL text.
- **Commands:** no shell, arguments as a list. On a remote server the script is constant and values travel as environment
  variables. A value that stands alone must not start with `-`, or the tool reads it as an option.
- **YAML, templates, headers:** use a serializer or escape for the exact place; never paste a value into text.
- **Pages:** no `dangerouslySetInnerHTML`. Check the scheme of a link that comes from data.
- **Changes over HTTP:** a GET changes nothing.
- **Addresses TimeOps connects to:** allowed schemes only, and the address is checked when connecting and on every redirect.
  Cloud metadata addresses are always refused.
- **Files and archives:** relative paths, checked against the root after resolving. Limit the number of entries and the size.
- **Limits:** everything from outside has one: length, count, depth, time.
- **Access:** look up an id together with its workspace, and declare a permission for every write.
- **Secrets** never reach logs, errors, command lines, URLs or answers. Compare them with
  `CryptographicOperations.FixedTimeEquals`; create them with `RandomNumberGenerator`.
- **SSH host keys** are pinned: a changed fingerprint refuses the connection.
- **SSH algorithms:** every connection goes through `SshNetConnection`, which removes SHA-1, CBC and 3DES (`SshAlgorithms`).
  Never add them back, and never open an SSH.NET client another way. RSA keys need at least 2048 bits.

## Test like an attacker

Write down how the value could be misused, turn that into tests, and run them before the fix: a red test is a hole found.
Test the engine (it refuses before anything runs) and the Api (400 with the field). Include valid values close to the limit.

| The value reaches | Try |
|---|---|
| a command | `--option=x`, `; id`, `$(id)`, a newline |
| SQL or a search | `'`, `--`, `%`, `_` |
| a page | `<img src=x onerror=…>`, `javascript:…` |
| a path or an archive | `../x`, `/etc/passwd`, a link out of the root, a very large entry |
| a URL | `file://`, `http://169.254.169.254`, a redirect to a blocked address |
| a template or YAML | a placeholder inside a value, quotes, a newline |
| an id | the same id from another workspace, a user without the permission |
| a limit | one over it, zero, negative, two requests at once |

What is already protected and what is still open: [security.md](../security.md).

Next: [Testing](testing.md).
