namespace TimeOps.Sources;

/// <summary>Already-decrypted credentials for one call. Never printed: <c>ToString()</c> hides the secret.</summary>
public abstract record SourceCredentials
{
    public static readonly SourceCredentials None = new NoCredentials();

    private const string Hidden = "****";
    private const string DefaultUsername = "git";

    /// <summary>Usernames hosts expect with a token when the user leaves it empty.</summary>
    private static readonly Dictionary<string, string> UsernamesByHost = new(StringComparer.Ordinal)
    {
        ["github.com"] = "x-access-token",
        ["gitlab.com"] = "oauth2",
        ["bitbucket.org"] = "x-token-auth",
    };

    /// <summary>Every username TimeOps may send with a token (masking covers each of them).</summary>
    internal static IReadOnlyList<string> KnownUsernames { get; } = [.. UsernamesByHost.Values, DefaultUsername];

    private SourceCredentials()
    {
    }

    public sealed record NoCredentials : SourceCredentials;

    /// <summary>HTTPS username + token (PAT, project / access token, app password). Sent as a Basic auth header.</summary>
    public sealed record HttpsToken(string Username, string Token) : SourceCredentials
    {
        public string EffectiveUsername(string host) =>
            !string.IsNullOrEmpty(Username) ? Username : UsernamesByHost.GetValueOrDefault(host, DefaultUsername);

        protected override bool PrintMembers(System.Text.StringBuilder builder)
        {
            builder.Append($"{nameof(Username)} = {Username}, {nameof(Token)} = {Hidden}");
            return true;
        }
    }
}
