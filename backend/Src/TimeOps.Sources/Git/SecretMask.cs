using System.Text;

namespace TimeOps.Sources.Git;

/// <summary>Hides a call's token (as is, as <c>user:token</c> and as its Basic base64) in git output before it is used.</summary>
internal sealed class SecretMask
{
    public const string Masked = "****";
    private readonly string[] _values;

    public SecretMask(SourceCredentials credentials)
    {
        if (credentials is not SourceCredentials.HttpsToken token || token.Token.Length == 0)
        {
            _values = [];
            return;
        }
        var users = SourceCredentials.KnownUsernames.Prepend(token.Username).Where(u => u.Length > 0).Distinct();
        _values = [.. users.SelectMany(u => new[] { Convert.ToBase64String(Encoding.UTF8.GetBytes($"{u}:{token.Token}")), $"{u}:{token.Token}" })
            .Append(token.Token).OrderByDescending(v => v.Length)];
    }

    public string Mask(string text) =>
        _values.Aggregate(text, (current, value) => current.Replace(value, Masked, StringComparison.Ordinal));
}
