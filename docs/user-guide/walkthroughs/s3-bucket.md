# Walkthrough: a bucket and a key for backups

The backup walkthroughs send their files to a bucket on **S3-compatible storage**. Any will do: a cloud provider's
object storage, or a server you run yourself. TimeOps does not install one for you. This page says what to create
there and what to write down; the walkthroughs only name the bucket and what its key may do.

| Used by | Bucket | The key may |
|---|---|---|
| [PostgreSQL backups](postgres-cnpg-backup.md) | `postgres-backups` | list, read, write, delete |
| [MongoDB backups](mongodb-psmdb-backup.md) | `mongo-backups` | list, read, write, delete |
| [OpenEverest](openeverest.md) | `everest-backups` | list, read, write, delete |
| [TimeOps backup](timeops-backup-s3.md) | `timeops-backups` | only write (its page has the policy) |

> **Status.** The backup walkthroughs were tested with a self-hosted S3-compatible storage in the same cluster. The
> names of menus and the way a policy is attached to a key differ per storage and are not covered here: look them up
> in your storage's documentation, then [check the key](#check-the-key).

## Where the storage should be

Backups must survive what they protect against. Storage in the same cluster often sits on the same node and disk as
the database: it helps after a mistaken delete, not after losing the node. Prefer storage on another machine or at a
provider, or keep a second copy there.

## Create the bucket and the key

1. **Create the bucket**, private (no public access).
2. **Create an access key** for this use only. Never use the storage's root or administrator key: whoever steals it
   from the cluster reaches every bucket.
3. **Limit the key to the bucket.** On storage with IAM-style policies, attach this one to the key's user (replace
   `<bucket>` twice):

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Sid": "BackupBucket",
         "Effect": "Allow",
         "Action": ["s3:ListBucket"],
         "Resource": "arn:aws:s3:::<bucket>"
       },
       {
         "Sid": "BackupObjects",
         "Effect": "Allow",
         "Action": ["s3:GetObject", "s3:PutObject", "s3:DeleteObject", "s3:AbortMultipartUpload"],
         "Resource": "arn:aws:s3:::<bucket>/*"
       }
     ]
   }
   ```

   Both statements are needed: listing applies to the bucket, the other actions to the objects in it (`/*`). Storage
   without such policies usually lets you pick the bucket and "read and write" when you create the key.
4. **Recommended:** turn on **versioning** for the bucket, with a **lifecycle rule** that deletes noncurrent versions
   after 7 days. If a stolen key deletes backups, you have a week to recover them.

## What to write down

| Setting | Value |
|---|---|
| Access key id and secret key | Many storages show the secret only once. Keep both as TimeOps workspace secrets, or where the walkthrough says; never in Git |
| Region | The one your storage names; self-hosted storage often uses `us-east-1` |
| Endpoint | See below. The walkthroughs write `https://s3.example.com`: replace it with yours |
| Path-style addressing | **On** for self-hosted storage: the bucket goes in the path (`https://s3.example.com/<bucket>`), because a bucket subdomain (`https://<bucket>.s3.example.com`) usually does not resolve there |

| The storage runs | Endpoint |
|---|---|
| At a provider or on another server | its `https://` URL |
| In the same cluster | `http://<service>.<namespace>.svc.cluster.local:<port>` (cluster → **Network → Services** shows the name and the port). The traffic is plain HTTP but stays inside the cluster |

## Check the key

With the [AWS CLI](https://aws.amazon.com/cli/), from a machine that reaches the endpoint:

```bash
export AWS_ACCESS_KEY_ID='<access key id>' AWS_SECRET_ACCESS_KEY='<secret key>' AWS_DEFAULT_REGION='<region>'
echo test > check.txt
aws --endpoint-url https://s3.example.com s3 cp check.txt s3://<bucket>/check.txt    # write
aws --endpoint-url https://s3.example.com s3 ls s3://<bucket>/                       # list
aws --endpoint-url https://s3.example.com s3 cp s3://<bucket>/check.txt -            # read: prints "test"
aws --endpoint-url https://s3.example.com s3 rm s3://<bucket>/check.txt              # delete
```

All four must work, except with a write-only key: there only the first one does, and the other three must be refused.

| Error | Likely cause |
|---|---|
| `AccessDenied` | The key exists but may not do this: the policy is not attached to it, names another bucket, or misses the `/*` line |
| `InvalidAccessKeyId`, `SignatureDoesNotMatch` | A wrong key id or secret, or the key is disabled |
| `Could not connect to the endpoint URL` | A wrong endpoint, or one that only works inside the cluster |

## Behind Cloudflare

When Cloudflare proxies the storage's hostname (a tunnel, or the orange cloud):

- **Every request must stay under 100 MB.** Backup tools upload large files in parts, so this is rarely a problem;
  a single large PUT fails.
- **Clients built on the AWS SDK for Go v2 can fail with `403`** (OpenEverest: "unable to connect to s3. Check your
  credentials"). They sign the `Accept-Encoding` header, Cloudflare rewrites it, and the signature no longer matches
  (seen on 2026-12-03). Use an endpoint that does not pass Cloudflare.
- **A `403` with an HTML page** comes from Cloudflare, not from the storage: Access, Bot Fight Mode or a WAF rule
  blocks the client. Exclude the S3 hostname from them.

Storage in the same cluster has none of these limits through its in-cluster endpoint.
