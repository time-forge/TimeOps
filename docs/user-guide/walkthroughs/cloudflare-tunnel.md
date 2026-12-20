# Walkthrough: Cloudflare Tunnel

Publish the cluster's web applications on your domain without opening a port: **cloudflared** runs in the cluster,
dials out to Cloudflare and receives the traffic of your hostnames through that connection. Checked against chart
`cloudflare-tunnel-remote` `0.1.2` (rendered with `helm template`) and cloudflared `2026.11.1`.

> **Example values.** Domain `example.com` on Cloudflare, an existing tunnel, k3s with its bundled Traefik. Every
> hostname goes to Traefik; Ingress objects in the cluster decide which application answers.

## Which chart

The Cloudflare repository (`https://cloudflare.github.io/helm-charts`, suggested on the **Charts** page) has two:

| Chart | Routes (hostname → service) live | Signs in with | Use it when |
|---|---|---|---|
| **`cloudflare-tunnel-remote`** (this page) | In the Cloudflare dashboard (**remotely managed** tunnel) | One **tunnel token** | You manage routes in Cloudflare and the cluster only runs the connector |
| `cloudflare-tunnel` | In the chart's values (`ingress`), **locally managed** | The tunnel's credentials file (account tag, tunnel id, secret) | You want routes in Git / TimeOps; DNS records are still created separately (by hand or external-dns) |

A tunnel is one or the other: do not give a dashboard-managed tunnel a local `ingress` list. To switch, create a new
tunnel.

On a **Docker host**, use the **Cloudflare Tunnel** template instead (Docker apps → New → Template): the same remotely
managed tunnel, one token, routes in the dashboard pointing at apps by name ([Docker apps](../docker-apps.md)).

With the wildcard setup below you rarely touch either: a new hostname is an Ingress in the cluster.

## 1. Prepare the tunnel in Cloudflare

**Zero Trust → Networks → Tunnels**:

1. Create a tunnel (type **Cloudflared**) or open the existing one.
2. Copy the **token**: the long `eyJ…` string in the install command (`cloudflared tunnel run --token eyJ…`). It is the
   tunnel's password: whoever has it can serve traffic for your hostnames. If it was ever committed or pasted
   somewhere, **refresh** it in the tunnel's settings first; connectors using the old token stop.
3. **Public Hostname** tab, add:

| Subdomain | Domain | Service |
|---|---|---|
| `*` | `example.com` | `HTTP` `traefik.kube-system.svc.cluster.local:80` |
| *(empty)* | `example.com` | `HTTP` `traefik.kube-system.svc.cluster.local:80` |

Cloudflare terminates HTTPS at its edge; inside the cluster the traffic is plain HTTP to Traefik. A hostname that
must skip Traefik (an admin UI with its own Service) gets its own row pointing at that Service; the most specific row
wins.

If the dashboard does not create the DNS record for the wildcard, add it under **DNS → Records**: `CNAME`, name `*`,
target `<tunnel id>.cfargotunnel.com`, **Proxied**.

## 2. Store the token

**Secrets → New secret**: `CLOUDFLARE_TUNNEL_TOKEN`, the token from step 1. It is stored encrypted and never shown
again. A variable group of its own is fine; scope it to the cluster and namespace `cloudflare`.

## 3. Install cloudflared

### Option A: the chart (simple)

**Charts** → repository **cloudflare** → `cloudflare-tunnel-remote` → version `0.1.2` → **Create application**:

| Field | Value |
|---|---|
| Cluster | your cluster |
| Name | `cloudflared` |
| Namespace | `cloudflare` (created on the first apply) |
| Source | **Helm repository** (filled in from the Charts page) |
| Variable groups | the group holding `CLOUDFLARE_TUNNEL_TOKEN` |

Values:

```yaml
cloudflare:
  tunnel_token: ${{ secrets.CLOUDFLARE_TUNNEL_TOKEN }}
replicaCount: 2
image:
  tag: "2026.11.1"   # pin it: the chart's default is "latest" with pullPolicy IfNotPresent, so nodes drift apart
```

**Plan** → **Apply**. The chart creates a Secret, a ServiceAccount and a Deployment, all named
`cloudflared-cloudflare-tunnel-remote` (application name + chart name). The token is put into the chart's Secret at
apply time; the stored values and the run history only hold the reference. No **Managed Secret** is needed.

> **What the chart ignores.** Its `values.yaml` lists `nodeSelector`, `tolerations`, `affinity`, `resources`,
> `podSecurityContext` and `securityContext`, but version `0.1.2` uses none of them in its templates: pods run on any
> node, without limits, as the image's user. The chart sets the replicas, the image and the token only. Need more?
> Use option B.

### Option B: Plain YAML (full control)

Use it to pin the connectors to some nodes (control-plane, an edge node), set resources or lock the container down.
**Applications → New application**, same cluster, name and namespace, Source **Plain YAML**, the same variable group:

```yaml
apiVersion: v1
kind: Secret
metadata:
  name: cloudflared-token
type: Opaque
stringData:
  TUNNEL_TOKEN: ${{ secrets.CLOUDFLARE_TUNNEL_TOKEN }}
---
apiVersion: apps/v1
kind: Deployment
metadata:
  name: cloudflared
spec:
  replicas: 2
  selector:
    matchLabels:
      app: cloudflared
  template:
    metadata:
      labels:
        app: cloudflared
    spec:
      # Optional: run on control-plane nodes only (k3s labels them "true").
      # nodeSelector:
      #   node-role.kubernetes.io/control-plane: "true"
      # tolerations:
      #   - key: node-role.kubernetes.io/control-plane
      #     operator: Exists
      #     effect: NoSchedule
      securityContext:
        runAsNonRoot: true
        runAsUser: 65532
      containers:
        - name: cloudflared
          image: cloudflare/cloudflared:2026.11.1
          args: ["tunnel", "--no-autoupdate", "--metrics", "0.0.0.0:2000", "run"]
          env:
            - name: TUNNEL_TOKEN
              valueFrom:
                secretKeyRef:
                  name: cloudflared-token
                  key: TUNNEL_TOKEN
          readinessProbe:
            httpGet:
              path: /ready            # 200 only while connected to Cloudflare
              port: 2000
            periodSeconds: 10
          livenessProbe:
            httpGet:
              path: /ready
              port: 2000
            initialDelaySeconds: 10
            periodSeconds: 10
            failureThreshold: 3
          resources:
            requests:
              cpu: 50m
              memory: 64Mi
            limits:
              memory: 256Mi
          securityContext:
            allowPrivilegeEscalation: false
            readOnlyRootFilesystem: true
            capabilities:
              drop: ["ALL"]
```

**Plan** → **Apply**. When `CLOUDFLARE_TUNNEL_TOKEN` changes, the application shows **secrets changed**; apply it
(or **Save and apply** on the secret) and the pods restart with the new token.

## 4. Check it

- The application is healthy and its pods are `Running` (cluster → **Workloads → Pods**, or the application's tree).
- Cloudflare: the tunnel is **Healthy** and lists one connector per replica.
- A hostname answers: `curl -I https://example.com` returns Traefik's answer (404 until an Ingress matches it).

A pod that restarts every few seconds usually has a wrong token: its log says so (pod → **Logs**).

## 5. Publish an application

With the wildcard, a new hostname is an Ingress next to the application, nothing in Cloudflare:

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: shop
  namespace: shop
spec:
  ingressClassName: traefik
  rules:
    - host: shop.example.com
      http:
        paths:
          - path: /
            pathType: Prefix
            backend:
              service:
                name: shop
                port:
                  number: 8080
```

Most charts create it from their values (`ingress.enabled: true`, `ingress.hosts`). No TLS section is needed:
Cloudflare serves the certificate.

The wildcard covers one level (`shop.example.com`, not `a.shop.example.com`). Another domain needs its own two rows in
step 1.

## Moving from a hand-applied cloudflared

A `kubectl apply`'d cloudflared (Deployment `cloudflared`, Secret `cloudflared-token`, ConfigMap
`cloudflared-config` in `cloudflare`) and the new application can run side by side: connectors of the same tunnel add
up.

- **Option A** uses other names (`cloudflared-cloudflare-tunnel-remote`): apply, wait until Cloudflare lists the new
  connectors, then delete the old objects:

  ```bash
  kubectl -n cloudflare delete deployment cloudflared
  kubectl -n cloudflare delete secret cloudflared-token
  kubectl -n cloudflare delete configmap cloudflared-config
  ```

- **Option B** uses the same names: turn on **Adopt existing objects** so TimeOps takes them over instead of reporting
  a conflict. Keep the selector `app: cloudflared` (a Deployment's selector cannot change). Delete the ConfigMap by
  hand afterwards: the token carries the tunnel id, so the `config.yaml` is no longer needed.

Never delete the namespace: the new application runs in it. Remove the token from any file or repository that held
it, and refresh it in Cloudflare if that file was ever pushed.

## Good to know

- **Replicas.** Two or more keep the tunnel up while a pod or node restarts. They are spread only by chance: with
  option B add `topologySpreadConstraints` (or a pod anti-affinity) when the cluster has several nodes.
- **Updates.** Change `image.tag` (A) or the image (B) and apply; Cloudflare supports a cloudflared release for about
  a year. Releases: `https://github.com/cloudflare/cloudflared/releases`.
- **Metrics.** Port `2000` serves `/metrics` (Prometheus) and `/ready` inside the cluster; nothing exposes it.
- **Uninstall** deletes the connector objects; the tunnel and its hostnames stay in Cloudflare (they show *Down*
  until a connector runs again). The namespace stays.
