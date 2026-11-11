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
    public const string ApplyPatchContentType = "application/apply-patch+yaml";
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
    public async Task<bool> DeleteAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"{path}?propagationPolicy={PropagationBackground}", null, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        await ReadAsync(response, ct).ConfigureAwait(false);
        return true;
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
