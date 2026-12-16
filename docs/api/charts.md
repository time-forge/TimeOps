# Charts API

The Charts page: public Helm repositories read **by URL**, live from their `index.yaml` (like `helm repo update`, without
saving the repository). Nothing is stored in the database. Private repositories, OCI registries and Artifact Hub search
come later.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/charts/repositories` | `ChartRepositoriesResponse { repositories[] { url, name?, suggested, appCount } }`: the Helm-repository URLs the workspace's applications use (most used first, `appCount` > 0), then built-in suggestions (`ChartSuggestions`: CloudNativePG, Percona, jetstack, ingress-nginx, prometheus-community, grafana, argo, longhorn, cloudflare; no Bitnami) | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/charts?repo=<url>[&refresh=true]` | `ChartListResponse { repoUrl, fetchedAt, charts[] { name, description?, icon?, latestVersion, latestAppVersion?, deprecated, versionCount } }`, charts by name; `latestVersion` = newest stable (SemVer), the newest pre-release only when there is no stable one | 400 `CHART_REPO_URL_INVALID`, 404 `WORKSPACE_NOT_FOUND`, 502 `CHART_REPO_UNREACHABLE` / `CHART_REPO_NOT_FOUND` / `CHART_REPO_TOO_LARGE` / `CHART_REPO_INVALID` |
| GET | `/api/v1/workspaces/{ws}/charts/{name}?repo=<url>[&version=<v>]` | `ChartDetailResponse { repoUrl, name, version, appVersion?, description?, home?, icon?, kubeVersion?, created?, deprecated, sources[], keywords[], maintainers[] { name, email?, url? }, versions[] { version, appVersion?, created?, prerelease, deprecated }, readme?, readmeTruncated, values?, valuesTruncated }`. No `version` = `latestVersion`. `readme` / `values`: the chart's own `README.md` / `values.yaml` from the version's archive (not subcharts'), null when missing, cut at 512 KiB | 404 `CHART_NOT_FOUND` / `CHART_VERSION_NOT_FOUND`, + the list's errors |

## Rules

- **URL:** an absolute `http(s)` URL without user info (no credentials in URLs), query or fragment; a trailing slash is dropped
  (`ChartRepositoryUrls`). The index is `<repo>/index.yaml`; archive URLs in it are absolute or relative to the
  repository (Helm's rule); other schemes are ignored.
- **Fresh data:** the index is read from the repository itself, never from a local Helm configuration. It is cached
  in memory for 5 minutes per repository, then revalidated with `If-None-Match` (a `304` keeps the parsed index);
  `refresh=true` revalidates at once. README / values are cached 30 minutes per archive URL. Bounded caches
  (`InMemoryChartIndexCache`: 32 indexes, 128 archives); a restart empties them.
- **Limits:** index ≤ 64 MiB, archive ≤ 20 MiB and ≤ 200 MiB once decompressed, 30 s per request, 5 redirects, 4 reads
  at a time (`HttpChartRepositoryReader`). Only the two files are read from the archive (the tar is streamed, other
  entries skipped).
- **Network:** any member of a workspace can make the Api fetch a URL they type, as with an application's Helm source. Every
  connection (redirects and archive hosts included) refuses link-local addresses (cloud metadata `169.254.169.254`,
  `fe80::/10`), multicast and unspecified addresses; private networks and loopback stay reachable on purpose
  (self-hosted ChartMuseum / Harbor). Errors name the host and HTTP status at most, never response content.
- **Create application:** the page links to `/applications/new?repoUrl=&chart=&version=`; the form opens with the
  source filled in. The chart's default values are not copied into the application (they apply anyway).
