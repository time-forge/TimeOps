using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Discovery;

namespace TimeOps.Kubernetes.Connection;

/// <summary>
/// Generic object calls for any kind (typed clients only cover built-in kinds): GET, server-side apply, DELETE.
/// Requests go through the client's handler pipeline and credentials.
/// </summary>
public sealed class KubeRest
{
    public const string FieldManager = "timeops";
    /// <summary>Field manager of writes made from the UI (edit, restart, scale): never <see cref="FieldManager"/>.</summary>
    public const string UiFieldManager = "timeops-ui";
    public const string ApplyPatchContentType = "application/apply-patch+yaml";
    public const string MergePatchContentType = "application/merge-patch+json";
    public const string StrategicMergePatchContentType = "application/strategic-merge-patch+json";
    /// <summary>Items per LIST request.</summary>
    public const int ListPageSize = 500;
    private const string ItemsField = "items";
    private const string ApiVersionField = "apiVersion";
    private const string KindField = "kind";
    private const string CoreApiVersion = "v1";
    private const string DeleteOptionsKind = "DeleteOptions";
    private const string PreconditionsField = "preconditions";
    private const string UidField = "uid";
    private const string LimitQuery = "?limit=";
    private const string ContinueQuery = "&continue=";
    private const string FieldManagerQuery = "?fieldManager=";
    private const string FieldSelectorQuery = "&fieldSelector=";
    private const string ContinueField = "continue";
    private const string JsonContentType = "application/json";
    private const string DryRunAll = "All";
    private const string PropagationBackground = "Background";

    private readonly k8s.Kubernetes _client;

    internal KubeRest(k8s.Kubernetes client) => _client = client;

    /// <summary><c>/api/v1[/namespaces/{ns}]/{plural}[/{name}]</c> or the <c>/apis/{group}/{version}</c> equivalent.</summary>
    public static string ObjectPath(ResourceRef resource, string? ns, string? name)
    {
        var path = new StringBuilder(resource.Group.Length == 0 ? $"/api/{resource.Version}" : $"/apis/{resource.Group}/{resource.Version}");
        if (resource.Namespaced && !string.IsNullOrEmpty(ns))
            path.Append("/namespaces/").Append(Uri.EscapeDataString(ns));
        path.Append('/').Append(resource.Plural);
        if (!string.IsNullOrEmpty(name))
            path.Append('/').Append(Uri.EscapeDataString(name));
        return path.ToString();
    }

    /// <summary>The object, or null when it does not exist (404).</summary>
    public async Task<JsonObject?> GetAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        return await ReadAsync(response, ct).ConfigureAwait(false);
    }

    /// <summary>Server-side apply as field manager <see cref="FieldManager"/>; <paramref name="dryRun"/> never persists.</summary>
    public async Task<JsonObject> ApplyAsync(string path, JsonObject body, bool dryRun, CancellationToken ct)
    {
        var query = $"?fieldManager={FieldManager}&force=true" + (dryRun ? $"&dryRun={DryRunAll}" : "");
        var content = new StringContent(body.ToJsonString(), Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue(ApplyPatchContentType);
        using var response = await SendAsync(HttpMethod.Patch, path + query, content, ct).ConfigureAwait(false);
        return await ReadAsync(response, ct).ConfigureAwait(false);
    }

    /// <summary>Deletes with background propagation; false when it was already gone (404).</summary>
    public Task<bool> DeleteAsync(string path, CancellationToken ct) => DeleteAsync(path, null, ct);

    /// <summary>
    /// Deletes with background propagation; false when it was already gone (404). With <paramref name="uid"/> the API
    /// server deletes only that exact object (<c>preconditions.uid</c>): an object recreated under the same name (a
    /// StatefulSet pod) answers 409 instead of being deleted.
    /// </summary>
    public async Task<bool> DeleteAsync(string path, string? uid, CancellationToken ct)
    {
        HttpContent? content = null;
        if (!string.IsNullOrEmpty(uid))
        {
            var options = new JsonObject
            {
                [ApiVersionField] = CoreApiVersion,
                [KindField] = DeleteOptionsKind,
                [PreconditionsField] = new JsonObject { [UidField] = uid },
            };
            content = new StringContent(options.ToJsonString(), Encoding.UTF8);
            content.Headers.ContentType = new MediaTypeHeaderValue(JsonContentType);
        }
        using var response = await SendAsync(HttpMethod.Delete, $"{path}?propagationPolicy={PropagationBackground}", content, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        await ReadAsync(response, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Lists a collection page by page (<c>limit</c> / <c>continue</c>) until it ends or <paramref name="cap"/> items
    /// were read; <c>Truncated</c> is true when more items exist.
    /// </summary>
    /// <param name="fieldSelector">Optional server-side filter, e.g. <c>involvedObject.uid=…</c> for an object's events.</param>
    public async Task<(IReadOnlyList<JsonObject> Items, bool Truncated)> ListAsync(string collectionPath, int cap, CancellationToken ct,
        string? fieldSelector = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cap);
        var items = new List<JsonObject>();
        string? next = null;
        do
        {
            var limit = Math.Min(ListPageSize, cap - items.Count);
            var query = LimitQuery + limit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + (fieldSelector is null ? string.Empty : FieldSelectorQuery + Uri.EscapeDataString(fieldSelector))
                + (next is null ? string.Empty : ContinueQuery + Uri.EscapeDataString(next));
            using var response = await SendAsync(HttpMethod.Get, collectionPath + query, null, ct).ConfigureAwait(false);
            var page = await ReadAsync(response, ct).ConfigureAwait(false);
            foreach (var item in page[ItemsField]?.AsArray() ?? [])
                if (item is JsonObject obj) items.Add((JsonObject)obj.DeepClone());
            next = (string?)page[Manifests.Manifest.MetadataField]?[ContinueField];
            if (string.IsNullOrEmpty(next)) return (items, false);
        }
        while (items.Count < cap);
        return (items, true);
    }

    /// <summary>
    /// Replaces the object (<c>PUT</c>) as field manager <see cref="UiFieldManager"/>. The body's
    /// <c>metadata.resourceVersion</c> makes it conditional: a concurrent change answers 409.
    /// </summary>
    public async Task<JsonObject> ReplaceAsync(string path, JsonObject body, CancellationToken ct)
    {
        var content = new StringContent(body.ToJsonString(), Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue(JsonContentType);
        using var response = await SendAsync(HttpMethod.Put, path + FieldManagerQuery + UiFieldManager, content, ct).ConfigureAwait(false);
        return await ReadAsync(response, ct).ConfigureAwait(false);
    }

    /// <summary>Merge or strategic-merge patch as field manager <see cref="UiFieldManager"/>.</summary>
    public async Task<JsonObject> PatchAsync(string path, JsonObject body, string patchContentType, CancellationToken ct)
    {
        var content = new StringContent(body.ToJsonString(), Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue(patchContentType);
        using var response = await SendAsync(HttpMethod.Patch, path + FieldManagerQuery + UiFieldManager, content, ct).ConfigureAwait(false);
        return await ReadAsync(response, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A plain-text sub-resource (pod logs); null when the object does not exist (404). Other failures (e.g. 400 for an
    /// unknown container) throw <see cref="KubeApiException"/> with the server's message. The text is never logged.
    /// </summary>
    public async Task<string?> GetTextAsync(string pathAndQuery, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, pathAndQuery, null, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        await ReadAsync(response, ct).ConfigureAwait(false);   // throws
        return null;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string pathAndQuery, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(_client.BaseUri, pathAndQuery)) { Content = content };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonContentType));
        if (_client.Credentials is { } credentials)
            await credentials.ProcessHttpRequestAsync(request, ct).ConfigureAwait(false);
        return await _client.HttpClient.SendAsync(request, ct).ConfigureAwait(false);
    }

    private static async Task<JsonObject> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        JsonNode? json = null;
        try { json = text.Length == 0 ? null : JsonNode.Parse(text); }
        catch (System.Text.Json.JsonException) { }
        if (response.IsSuccessStatusCode)
            return json as JsonObject ?? [];
        throw new KubeApiException(response.StatusCode, (string?)json?["reason"], (string?)json?["message"]);
    }
}

/// <summary>The API server refused a request; <see cref="Exception.Message"/> is the server's own message.</summary>
public sealed class KubeApiException(HttpStatusCode status, string? reason, string? message)
    : Exception(string.IsNullOrWhiteSpace(message) ? $"the API server answered {(int)status} {reason}".TrimEnd() : message)
{
    public HttpStatusCode Status { get; } = status;

    public string? Reason { get; } = reason;
}
