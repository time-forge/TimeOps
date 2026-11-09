using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>Same JSON shape as the Api (enums as snake_case strings).</summary>
public static class TestJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };
}
