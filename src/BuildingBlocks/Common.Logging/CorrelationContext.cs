using System.Diagnostics;
using Serilog.Context;

namespace Common.Logging;

/// <summary>
/// Ambient correlation id for the current logical operation (HTTP request, gRPC call or message consumption).
/// Flows through <c>async/await</c> via <see cref="AsyncLocal{T}"/>, so outgoing HTTP/gRPC calls and published
/// messages can pick it up without any plumbing in business code.
/// </summary>
public static class CorrelationContext
{
    public const string HeaderName = "X-Correlation-ID";
    public const string LogPropertyName = "CorrelationId";
    public const string ActivityTagName = "correlation.id";

    private const int MaxLength = 64;
    private static readonly AsyncLocal<string?> Holder = new();

    /// <summary>The correlation id of the current operation, or <c>null</c> when none has been started.</summary>
    public static string? Current => Holder.Value;

    public static string NewId() => Activity.Current?.TraceId.ToHexString() is { Length: > 0 } traceId && traceId != "00000000000000000000000000000000"
        ? traceId
        : Guid.NewGuid().ToString("N");

    /// <summary>
    /// Accepts caller supplied ids only when they are short and made of safe characters,
    /// which prevents log injection / index pollution through the header.
    /// </summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Starts a correlation scope: sets <see cref="Current"/>, tags the current <see cref="Activity"/>
    /// and pushes the id into the Serilog <see cref="LogContext"/>. Dispose to restore the previous value.
    /// </summary>
    public static IDisposable Begin(string? correlationId)
    {
        var id = IsValid(correlationId) ? correlationId! : NewId();
        var previous = Holder.Value;
        Holder.Value = id;

        Activity.Current?.SetTag(ActivityTagName, id);
        var logScope = LogContext.PushProperty(LogPropertyName, id);

        return new Scope(previous, logScope);
    }

    private sealed class Scope(string? previous, IDisposable logScope) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            logScope.Dispose();
            Holder.Value = previous;
        }
    }
}
