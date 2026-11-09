using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeOps.Api.Configs;

internal static class JsonConfig
{
    /// <summary>
    /// Enums as snake_case strings ("ssh_key", "host_key_changed"); polymorphic bodies may put their discriminator
    /// (<c>method</c>) anywhere in the object; numbers must be JSON numbers.
    /// </summary>
    public static IServiceCollection AddTimeOpsJson(this IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
            options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
            // Numbers are numbers: the web default also accepts "22", which makes OpenAPI type them `number | string`.
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });
}
