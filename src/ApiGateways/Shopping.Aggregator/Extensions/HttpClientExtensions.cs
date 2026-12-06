using System.Net.Http.Json;
using System.Text.Json;

namespace Shopping.Aggregator.Extensions;

public static class HttpClientExtensions
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Deserializes a successful response. A non-success status throws an <see cref="HttpRequestException"/>
    /// that keeps the downstream <c>StatusCode</c>, which the global exception handler maps to 404 / 502.
    /// </summary>
    public static async Task<T> ReadContentAs<T>(this HttpResponseMessage response, CancellationToken cancellationToken = default)
    {
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException($"The response from {response.RequestMessage?.RequestUri} was empty.");
    }
}
