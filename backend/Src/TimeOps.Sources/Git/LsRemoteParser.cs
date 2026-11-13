namespace TimeOps.Sources.Git;

/// <summary>
/// Finds a revision in <c>git ls-remote --symref</c> output. Order: <c>HEAD</c> (through its symref), the branch, the tag
/// (annotated tags peeled through <c>^{}</c>), a full ref as written. A name that is both a branch and a tag is ambiguous.
/// </summary>
internal static class LsRemoteParser
{
    public const string Head = "HEAD";
    public const string HeadsPrefix = "refs/heads/";
    public const string TagsPrefix = "refs/tags/";
    private const string SymrefPrefix = "ref: ";
    private const string Peeled = "^{}";
    private const char Tab = '\t';

    public static ResolvedRevision? Match(string output, string revision)
    {
        var refs = new Dictionary<string, string>(StringComparer.Ordinal);
        var peeled = new Dictionary<string, string>(StringComparer.Ordinal);
        string? headTarget = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(Tab);
            if (parts.Length != 2) continue;
            if (parts[0].StartsWith(SymrefPrefix, StringComparison.Ordinal))
            {
                if (parts[1] == Head) headTarget = parts[0][SymrefPrefix.Length..];
                continue;
            }
            if (parts[1].EndsWith(Peeled, StringComparison.Ordinal)) peeled[parts[1][..^Peeled.Length]] = parts[0];
            else refs[parts[1]] = parts[0];
        }

        string Commit(string name) => peeled.GetValueOrDefault(name) ?? refs[name];

        if (revision == Head)
            return refs.ContainsKey(Head) ? new ResolvedRevision(Commit(Head), headTarget) : null;

        var branch = HeadsPrefix + revision;
        var tag = TagsPrefix + revision;
        var isBranch = refs.ContainsKey(branch);
        var isTag = refs.ContainsKey(tag);
        if (isBranch && isTag)
            throw new SourceException(SourceErrorKind.AmbiguousRevision,
                $"'{revision}' is both a branch and a tag; write {branch} or {tag}.");
        if (isBranch) return new ResolvedRevision(Commit(branch), branch);
        if (isTag) return new ResolvedRevision(Commit(tag), tag);
        return revision.StartsWith(ResolvedRevision.RefsPrefix, StringComparison.Ordinal) && refs.ContainsKey(revision)
            ? new ResolvedRevision(Commit(revision), revision)
            : null;
    }
}
