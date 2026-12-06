using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Session.MiddlewarePipeline;

/// <summary>Class-based middleware: constructed ONCE (singleton), so per-request services go into InvokeAsync parameters.</summary>
public sealed class TimingMiddleware(RequestDelegate next, ILogger<TimingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        Pipeline.Mark(context, "Timing: before");

        // Headers cannot be changed once the response started, so hook OnStarting.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["Server-Timing"] = $"app;dur={stopwatch.Elapsed.TotalMilliseconds:0.0}";
            return Task.CompletedTask;
        });

        await next(context);                                   // <-- everything below this line in the pipeline runs here

        logger.LogInformation("{Method} {Path} -> {Status} in {Elapsed} ms", context.Request.Method, context.Request.Path,
            context.Response.StatusCode, stopwatch.ElapsedMilliseconds);   // the "way back out" of the pipeline
    }
}

/// <summary>A middleware that SHORT-CIRCUITS: it can answer by itself and never call next, so nothing after it runs.</summary>
public sealed class GatekeeperMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        Pipeline.Mark(context, "Gatekeeper: before");

        if (context.Request.Headers.ContainsKey("X-Block"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Blocked by Gatekeeper middleware (short circuit). The endpoint never ran.", pipeline = Pipeline.Get(context) });
            return;                                            // no 'await next(...)'
        }

        await next(context);
    }
}

public static class Pipeline
{
    private const string Key = "pipeline-trace";

    public static void Mark(HttpContext context, string step)
    {
        if (context.Items[Key] is not List<string> list)
        {
            context.Items[Key] = list = [];
        }

        list.Add(step);
    }

    public static IReadOnlyList<string> Get(HttpContext context) => context.Items[Key] as List<string> ?? [];
}

public sealed class DomainException(string message) : Exception(message);

/// <summary>Expected business errors -> 400 ProblemDetails.</summary>
public sealed class DomainExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not DomainException)
        {
            return false;                                      // not mine: the next registered handler gets a chance
        }

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = 400, Title = "Business rule violated", Detail = exception.Message },
        });
    }
}

/// <summary>Everything else -> 500 ProblemDetails WITHOUT leaking internals; the trace id links it to the log entry.</summary>
public sealed class UnhandledExceptionHandler(ILogger<UnhandledExceptionHandler> logger, IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        logger.LogError(exception, "Unhandled exception for {Path}", httpContext.Request.Path);   // full detail goes to the LOG only

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = 500,
                Title = "Something went wrong",
                Detail = "The error was logged. Quote the traceId when you contact support.",
                Extensions = { ["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier },
            },
        });
    }
}

public sealed class DatabaseState
{
    public volatile bool Up = true;
}

public sealed class DatabaseHealthCheck(DatabaseState state) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(state.Up ? HealthCheckResult.Healthy("database reachable") : HealthCheckResult.Unhealthy("database is down"));
}

public sealed record CreateOrderRequest(string? Customer, int Quantity);
