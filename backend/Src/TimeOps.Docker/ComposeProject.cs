using System.Text.RegularExpressions;

namespace TimeOps.Docker;

/// <summary>
/// A Docker Compose project managed by TimeOps: the name is the application's compose project (a DNS label), the files live in
/// <c>$HOME/.timeops/docker/&lt;name&gt;</c> of the login user on the Docker host.
/// </summary>
public sealed partial record ComposeProject
{
    public const int NameMaxLength = 63;
    public const string ComposeFileName = "compose.yaml";
    /// <summary>Under the login user's home on the host; the script appends the project name.</summary>
    public const string BaseDirectory = ".timeops/docker";

    public ComposeProject(string name)
    {
        if (!IsValidName(name)) throw new ArgumentException("A compose project name is a lowercase DNS label (letters, digits, '-').", nameof(name));
        Name = name;
    }

    public string Name { get; }

    /// <summary>Lowercase letters, digits and '-', starts and ends with a letter or digit, at most <see cref="NameMaxLength"/>.</summary>
    public static bool IsValidName(string? name) => name is { Length: > 0 and <= NameMaxLength } && NameRegex().IsMatch(name);

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?\\z")]
    private static partial Regex NameRegex();
}
