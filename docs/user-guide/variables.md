# Variables

A **variable** is a piece of configuration that is not secret, saved once and used by many applications: an API address,
a log level, a public hostname. Write `${{ vars.NAME }}` where the value belongs; TimeOps fills it in on every plan and
apply.

## Variable or secret?

| | Variable | Secret |
|---|---|---|
| Use it for | Addresses, log levels, feature flags | Passwords, tokens, private keys |
| Reference | `${{ vars.API_URL }}` | `${{ secrets.DB_PASSWORD }}` |
| Who can read the value | **Every member of the workspace** | Nobody, once saved |
| In logs, plans and run pages | Shown | Hidden |
| Where on Kubernetes | Any text value (in a Secret: `stringData`) | Only inside a Secret |

When in doubt, make it a secret. A variable and a secret may have the same name; they never replace each other.

## Create and use one

1. **Configuration → Variables → New variable**: a name (saved as `API_URL` style), a value and a group.
2. In an application's values, manifests or compose file, click **Insert variable**, or type the reference.

In a Kubernetes ConfigMap:

```yaml
apiVersion: v1
kind: ConfigMap
metadata:
  name: web
data:
  API_URL: ${{ vars.API_URL }}
```

In a compose file:

```yaml
services:
  web:
    image: nginx:1.29
    environment:
      API_URL: ${{ vars.API_URL }}
```

3. **Plan** to see the result, then **Apply**. The run page lists every variable the run used, with its value.

In a one-line mapping, quote the reference: `{ API_URL: "${{ vars.API_URL }}" }`.

## One application, several environments

Variables and secrets live in the same **variable groups**. Give each environment a group with the **same names** and
different values, and pick the group on the application:

| Group | `API_URL` |
|---|---|
| `dev` | `https://api.dev.example.com` |
| `production` | `https://api.example.com` |

A name is looked up in the picked group first, then in `default`, which every application shares. A group's limits (cluster,
namespace, environment) apply to its variables too. **Groups** on the Variables and Secrets pages opens the same list.

## Change a value

After an edit, applications that use the variable show that they need an apply.

- **Kubernetes**: choose **Save and apply** to re-run them, one per cluster at a time, or apply each one yourself.
- **Docker**: open the app and click **Apply**.

Then the containers that read the value restart:

| The value is in | What happens on apply |
|---|---|
| A container's environment | It restarts |
| A ConfigMap or Secret a Deployment, StatefulSet, DaemonSet or CronJob reads | Its pods are replaced (a CronJob: from its next run) |
| A `configs:` `content:` of a compose file | The containers using that config are recreated |
| A ConfigMap or Secret a Job reads | The Job is not run again |

On Docker, changing the **text** of a `configs:` `content:` by hand does not recreate the container: Compose does not
notice it. Give the config a new name, or put the part that changes in a variable.

## Combine a variable with a secret

A variable cannot contain a reference. Build the combined text in the application instead. On Kubernetes it goes in a Secret:

```yaml
apiVersion: v1
kind: Secret
metadata:
  name: web-db
stringData:
  DATABASE_URL: postgres://app:${{ secrets.DB_PASSWORD }}@${{ vars.DB_HOST }}:5432/app
```

In a compose file it can go in any value.

## Limits

- A value holds up to 4000 bytes. Put larger files in a volume or in the application's own files.
- A variable always gives text. In plain YAML, a field that needs a number (`replicas`, `containerPort`) cannot use one.
  In Helm values it works when the chart prints the value into that field.
- References work in values, not in keys, nor in an object's kind, name or namespace.
- A Docker template's inputs do not accept variables yet. Use a compose file.
- To keep the text `${{ … }}` as it is, write `$${{ … }}`.

With a **Helm chart**, TimeOps sees only the text the chart produced, so three cases need care:

- A chart that transforms a value first (a hash, for example) does not restart its pods when the variable changes.
- A value under 4 characters (`80`, `on`) inside a longer text of a Secret does not restart the pods. Restart the workload
  yourself, or give the value a key of its own.
- When a chart puts a **generated password** and a variable in the same Secret value (a connection string), TimeOps keeps
  the password and changes only the variable's part. If it cannot tell the parts apart (the value is under 4 characters,
  or also appears elsewhere in that text), it keeps the whole old text, and the run lists the key as kept. The same goes
  for the first apply after you replace a fixed text with a variable of another value. **Overwrite secrets** writes
  everything again, the generated password included.

## Delete

A variable cannot be deleted while an application uses it. The message names those applications: remove the reference, save,
and on Kubernetes also **Apply**, because a chart's own references are read again only then. The name cannot be changed: create a new variable, switch the applications, then delete the old one.

## Who may change variables

Every member can read them. Changing them needs the **variables.edit** permission, and **Save and apply** also needs
**apps.deploy**. Creating and changing groups needs **secrets.edit**.
