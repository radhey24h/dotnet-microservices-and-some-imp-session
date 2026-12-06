using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Session.Idempotency;

public sealed class IdempotencyEntry(string requestHash)
{
    public string RequestHash { get; } = requestHash;
    public bool Completed { get; set; }
    public int StatusCode { get; set; }
    public string? Body { get; set; }
}

public enum BeginResult { Started, InProgress, Completed, KeyReuseMismatch }

/// <summary>
/// Remembers what happened for each Idempotency-Key. In production this is a table/Redis with a TTL (e.g. 24 h), and the
/// "begin" step is an atomic insert (unique key). Here a ConcurrentDictionary.TryAdd plays that role.
/// </summary>
public sealed class IdempotencyStore
{
    private readonly ConcurrentDictionary<string, IdempotencyEntry> _entries = new();

    public int Count => _entries.Count;

    public BeginResult Begin(string key, string requestHash, out IdempotencyEntry entry)
    {
        var created = new IdempotencyEntry(requestHash);
        entry = _entries.GetOrAdd(key, created);                       // atomic: exactly ONE caller wins the race

        if (ReferenceEquals(entry, created))
        {
            return BeginResult.Started;
        }

        if (entry.RequestHash != requestHash)
        {
            return BeginResult.KeyReuseMismatch;
        }

        return entry.Completed ? BeginResult.Completed : BeginResult.InProgress;
    }

    public void Complete(IdempotencyEntry entry, int statusCode, string? body)
    {
        entry.StatusCode = statusCode;
        entry.Body = body;
        entry.Completed = true;
    }

    /// <summary>Failures (exceptions, 5xx) are NOT remembered: the client must be able to retry them.</summary>
    public void Abandon(string key) => _entries.TryRemove(key, out _);

    public void Reset() => _entries.Clear();
}

/// <summary>
/// Endpoint filter that makes a POST safe to retry:
/// <list type="bullet">
/// <item>no header -> 400</item>
/// <item>first time -> run the endpoint, remember status + body</item>
/// <item>same key again, same request -> replay the remembered response, do NOT run the endpoint</item>
/// <item>same key while the first call is still running -> 409</item>
/// <item>same key, different request body -> 422 (a client bug)</item>
/// </list>
/// </summary>
public sealed class IdempotencyFilter(IdempotencyStore store, ILogger<IdempotencyFilter> logger) : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;

        var header = http.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return Results.Problem(statusCode: 400, title: "Missing header", detail: $"Send an '{HeaderName}' header (any unique string, e.g. a GUID) so this request can be retried safely.");
        }

        // Scope the key to the endpoint (and, in a real app, to the authenticated user/tenant).
        var key = $"{http.Request.Method} {http.Request.Path}|{header}";
        var hash = Hash(context.Arguments.OfType<IIdempotentRequest>());

        switch (store.Begin(key, hash, out var entry))                                   // <-- breakpoint: the decision point
        {
            case BeginResult.Completed:
                logger.LogInformation("Replaying stored response for key {Key}", header);
                http.Response.Headers["Idempotent-Replayed"] = "true";
                return Results.Text(entry.Body ?? string.Empty, "application/json", Encoding.UTF8, entry.StatusCode);

            case BeginResult.InProgress:
                http.Response.Headers.RetryAfter = "1";
                return Results.Problem(statusCode: 409, title: "Request in progress", detail: "The first request with this key is still running. Retry shortly.");

            case BeginResult.KeyReuseMismatch:
                return Results.Problem(statusCode: 422, title: "Idempotency key reuse", detail: "This key was already used with a different request body.");
        }

        try
        {
            var result = await next(context);

            // Capture status + body of the first real response so it can be replayed.
            var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
            if (status >= 500)
            {
                store.Abandon(key);
                return result;
            }

            var body = result is IValueHttpResult { Value: { } value } ? JsonSerializer.Serialize(value, JsonSerializerOptions.Web) : null;
            store.Complete(entry, status, body);
            return result;
        }
        catch
        {
            store.Abandon(key);        // unexpected failure: allow a clean retry
            throw;
        }
    }

    private static string Hash(IEnumerable<IIdempotentRequest> requests)
    {
        var json = JsonSerializer.Serialize(requests.Cast<object>(), JsonSerializerOptions.Web);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}
