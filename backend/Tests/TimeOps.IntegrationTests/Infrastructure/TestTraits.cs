namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>
/// Trait names and values for <c>[Trait(...)]</c>. Security tests carry <c>Category=Security</c> so they can run alone:
/// <c>dotnet test --solution TimeOps.slnx --filter-trait "Category=Security"</c> (docs/security.md SEC-101).
/// </summary>
public static class TestTraits
{
    public const string Category = "Category";
    public const string Security = "Security";
}
