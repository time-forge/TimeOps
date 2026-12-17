# Reset a password

TimeOps has no "Forgot password" link. If you cannot sign in (a forgotten password, or the only admin is locked out),
reset the password on the machine or container that runs TimeOps. Anyone who can run commands there can already read
its database, so being on the host is what authorizes the reset.

The command:

- sets the new password (at least 8 characters, with a digit, an upper-case letter, a lower-case letter and a symbol);
- unlocks the account, also when a system admin locked it;
- turns [two-factor authentication](two-factor.md) off, so a lost phone does not keep you out: set it up again afterwards;
- signs the user out everywhere else within 5 minutes;
- records `user.password_reset` in the [audit log](audit-log.md), with **System** as the actor.

The new password never appears on screen, in the command line or in logs.

## On your machine (development)

From the `backend` folder of the repository, with the same settings the Api uses:

```bash
dotnet run --project Src/TimeOps.Api -- reset-password --email you@example.com
# New password: ********
# Confirm password: ********
# Password reset for you@example.com. The account is unlocked and two-factor authentication is off; its other sessions end within 5 minutes.
```

The `--` passes the rest to TimeOps instead of to `dotnet`. The Api may keep running.

## Docker

Run it inside the running container, so it uses the same database volume and settings:

```bash
docker exec -it timeops ./TimeOps.Api reset-password --email you@example.com
```

`-it` lets you type the password without echo. In a script, pipe it instead:

```bash
printf '%s\n' "$NEW_PASSWORD" | docker exec -i timeops ./TimeOps.Api reset-password --email you@example.com --password-stdin
```

## Kubernetes

```bash
kubectl -n timeops exec -it deploy/timeops -- ./TimeOps.Api reset-password --email you@example.com
```

- **SQLite** (one replica, the database file on a volume): this reaches the pod that holds the file.
- **Postgres**: any pod works; they share the database.

Without `kubectl exec` (GitOps, CI), run a one-off Job with the Api's image and settings, and the password in a Secret:

```yaml
apiVersion: batch/v1
kind: Job
metadata: { name: timeops-reset-password, namespace: timeops }
spec:
  ttlSecondsAfterFinished: 300
  template:
    spec:
      restartPolicy: Never
      containers:
        - name: reset
          image: <the image the Api runs>
          envFrom: [{ secretRef: { name: timeops-config } }]   # the Api's Database settings
          args: ["reset-password", "--email", "you@example.com", "--password-file", "/reset/password"]
          volumeMounts: [{ name: reset, mountPath: /reset, readOnly: true }]
      volumes: [{ name: reset, secret: { secretName: timeops-reset-password } }]
```

Delete the `timeops-reset-password` Secret afterwards. `--password-file` needs no shell, so it also works with
distroless images.

> The Docker commands were tested on 2026-11-23 with the image `ghcr.io/time-forge/timeops` (`docs/releases.md`). The
> TimeOps Kubernetes manifests are not published yet; the namespace and the Deployment name above are the planned ones.

## When it fails

| Message | Meaning |
|---|---|
| `No user has the email '…'` | Check the address: it is the email you sign in with |
| `password: …` lines | The password breaks a rule; the line says which |
| `The passwords do not match.` | The two typed passwords differ; nothing changed |
| `No terminal to ask for the password` | Input is redirected: add `--password-stdin` or `--password-file` |
| `reset-password failed: SqliteException` / `NpgsqlException` | Wrong database settings, or the Api never started against this database (the command does not create or migrate it). Only the error type is shown, since database messages can quote connection details |

Exit codes for scripts: `0` done, `1` failed, `2` wrong arguments. `TimeOps.Api reset-password --help` prints the
options.
