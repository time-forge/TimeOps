using System.Reflection;
using System.Text.RegularExpressions;
using TimeOps.Application;
using TimeOps.Application.Common;
using Xunit;

namespace TimeOps.IntegrationTests.Conventions;

/// <summary>
/// Guards the error contract (.claude/rules/backend.md "Errors"): every code is a constant in an
/// <c>XxxErrors.Codes</c> class, UPPER_SNAKE_CASE, prefixed by its feature, and unique across the Api.
/// </summary>
public sealed partial class ErrorCatalogTests
{
    private const string CatalogSuffix = "Errors";
    private const string CodesClass = "Codes";

    [GeneratedRegex("^[A-Z][A-Z0-9]*(_[A-Z0-9]+)*$")]
    private static partial Regex UpperSnakeCase();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex WordBoundary();

    private static readonly IReadOnlyList<(Type Catalog, string Name, string Code)> AllCodes =
        typeof(ApplicationSetup).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: true, IsSealed: true } && type.Name.EndsWith(CatalogSuffix, StringComparison.Ordinal))
            .SelectMany(catalog => (catalog.GetNestedType(CodesClass)?.GetFields(BindingFlags.Public | BindingFlags.Static) ?? [])
                .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(string))
                .Select(field => (catalog, field.Name, (string)field.GetRawConstantValue()!)))
            .ToList();

    [Fact]
    public void Catalogs_AreFound() => Assert.NotEmpty(AllCodes);

    [Fact]
    public void EveryCode_IsUpperSnakeCase()
    {
        var invalid = AllCodes.Where(c => !UpperSnakeCase().IsMatch(c.Code)).Select(c => $"{c.Catalog.Name}.{c.Name} = {c.Code}");
        Assert.Empty(invalid);
    }

    [Fact]
    public void EveryCode_IsUnique()
    {
        var duplicates = AllCodes.GroupBy(c => c.Code).Where(g => g.Count() > 1).Select(g => g.Key);
        Assert.Empty(duplicates);
    }

    [Fact]
    public void FeatureCodes_StartWithTheFeaturePrefix()
    {
        // WorkspaceErrors → "WORKSPACE_"; CommonErrors holds shared codes without a prefix.
        var wrong = AllCodes
            .Where(c => c.Catalog != typeof(CommonErrors))
            .Where(c => !c.Code.StartsWith(Prefix(c.Catalog), StringComparison.Ordinal))
            .Select(c => $"{c.Catalog.Name}.{c.Name} = {c.Code} (expected prefix {Prefix(c.Catalog)})");
        Assert.Empty(wrong);
    }

    private static string Prefix(Type catalog) =>
        WordBoundary().Replace(catalog.Name[..^CatalogSuffix.Length], "_").ToUpperInvariant() + "_";
}
