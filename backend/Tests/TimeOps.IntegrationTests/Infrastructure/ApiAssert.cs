using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using TimeOps.Api;
using Xunit;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>Assertions for the response envelope and the error standard (.claude/rules/backend.md "Errors").</summary>
public static partial class ApiAssert
{
    /// <summary>W3C trace id: 32 lowercase hex characters.</summary>
    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex TraceIdRegex();

    public static async Task<T> Success<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<T>>(TestJson.Options, TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.True(body.Success);
        Assert.Matches(TraceIdRegex(), body.TraceId);
        return body.Data;
    }

    public static async Task<ApiError> Error(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(TestJson.Options, TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.False(body.Success);
        Assert.Matches(TraceIdRegex(), body.TraceId);
        Assert.Equal(code, body.Error.Code);
        Assert.False(string.IsNullOrWhiteSpace(body.Error.Message));
        return body.Error;
    }
}
