namespace TimeOps.Sources;

/// <summary>Who a snapshot belongs to (<c>app-run</c>, later <c>build-job</c>); prune asks the caller whether it is still active.</summary>
public sealed record WorkOwner
{
    public const int KindMaxLength = 30;

    public WorkOwner(string kind, Guid id)
    {
        if (string.IsNullOrEmpty(kind) || kind.Length > KindMaxLength || !kind.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
            throw new SourceException(SourceErrorKind.InvalidInput, "The work owner kind must be lowercase letters, digits or '-'.");
        Kind = kind;
        Id = id;
    }

    public string Kind { get; }
    public Guid Id { get; }

    public string DirectoryName => $"{Kind}-{Id:N}";
}
