using System.Text.Json;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TimeOps.Infra.Configurations;

/// <summary>Shared EF conversions: enums as lowercase snake_case text, small value objects as bounded JSON text.</summary>
internal static class ValueConversions
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Enum length bound: every stored enum name fits.</summary>
    public const int EnumMaxLength = 20;

    /// <summary><c>SshKey</c> ↔ <c>"ssh_key"</c> (same spelling as the Api's JSON).</summary>
    public static PropertyBuilder<TEnum> HasSnakeCaseConversion<TEnum>(this PropertyBuilder<TEnum> property)
        where TEnum : struct, Enum =>
        property
            .HasConversion(
                value => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()),
                text => Enum.Parse<TEnum>(text.Replace("_", "", StringComparison.Ordinal), ignoreCase: true))
            .HasMaxLength(EnumMaxLength);

    /// <summary>Immutable record stored as JSON text with a max length (portable: no jsonb).</summary>
    public static PropertyBuilder<T?> HasJsonConversion<T>(this PropertyBuilder<T?> property, int maxLength)
        where T : class =>
        property
            .HasConversion(
                value => value == null ? null : JsonSerializer.Serialize(value, Json),
                text => text == null ? null : JsonSerializer.Deserialize<T>(text, Json))
            .HasMaxLength(maxLength);
}
