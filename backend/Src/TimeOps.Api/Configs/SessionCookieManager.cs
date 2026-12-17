using Microsoft.AspNetCore.Authentication.Cookies;

namespace TimeOps.Api.Configs;

/// <summary>
/// docs/security.md SEC-02: over HTTPS the session cookie carries the <c>__Host-</c> prefix, so a browser accepts it from
/// this host only and an app on a sibling domain cannot set it. Plain http (first access by IP address, desktop,
/// development) keeps the plain name: browsers refuse the prefix there. Over HTTPS the plain name is never read, or a
/// sibling domain could still set that one.
/// </summary>
public sealed class SessionCookieManager : ICookieManager
{
    public const string HostPrefix = "__Host-";

    private readonly ChunkingCookieManager _cookies = new();

    public string? GetRequestCookie(HttpContext context, string key) =>
        _cookies.GetRequestCookie(context, NameFor(context, key));

    public void AppendResponseCookie(HttpContext context, string key, string? value, CookieOptions options) =>
        _cookies.AppendResponseCookie(context, NameFor(context, key), value, options);

    public void DeleteCookie(HttpContext context, string key, CookieOptions options) =>
        _cookies.DeleteCookie(context, NameFor(context, key), options);

    private static string NameFor(HttpContext context, string key) =>
        context.Request.IsHttps ? HostPrefix + key : key;
}
