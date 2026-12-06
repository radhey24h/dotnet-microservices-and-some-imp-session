using System.Diagnostics;
using Grpc.Core;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Logging;

/// <summary>
/// Turns every unhandled exception into an RFC 7807 problem response that carries the <c>correlationId</c>,
/// and logs it exactly once together with that id, so a failure reported by a user can be located in Kibana
/// with a single query. Service specific handlers (e.g. Ordering validation) can be registered before this one.
/// </summary>
public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation("Request {Method} {Path} was cancelled by the client", httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var (status, title) = Map(exception);

        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception while processing {Method} {Path} -> {StatusCode}",
                httpContext.Request.Method, httpContext.Request.Path, status);
        }
        else
        {
            logger.LogWarning(exception, "Request {Method} {Path} failed with {StatusCode}: {Message}",
                httpContext.Request.Method, httpContext.Request.Path, status, exception.Message);
        }

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            // never leak internals of server errors outside of Development
            Detail = status < 500 || environment.IsDevelopment()
                ? exception.Message
                : "An unexpected error occurred. Please quote the correlation id when contacting support.",
            Instance = httpContext.Request.Path
        };

        httpContext.Response.StatusCode = status;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problem
        });
    }

    private static (int Status, string Title) Map(Exception exception) => exception switch
    {
        BadHttpRequestException => (StatusCodes.Status400BadRequest, "Bad request"),
        KeyNotFoundException => (StatusCodes.Status404NotFound, "Resource not found"),
        RpcException rpc => rpc.StatusCode switch
        {
            StatusCode.NotFound => (StatusCodes.Status404NotFound, "Resource not found"),
            StatusCode.InvalidArgument => (StatusCodes.Status400BadRequest, "Bad request"),
            StatusCode.DeadlineExceeded => (StatusCodes.Status504GatewayTimeout, "Downstream service timed out"),
            StatusCode.Unavailable => (StatusCodes.Status503ServiceUnavailable, "Downstream service unavailable"),
            _ => (StatusCodes.Status502BadGateway, "Downstream service failed")
        },
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => (StatusCodes.Status404NotFound, "Resource not found"),
        HttpRequestException => (StatusCodes.Status502BadGateway, "Downstream service failed"),
        TimeoutException => (StatusCodes.Status504GatewayTimeout, "Downstream service timed out"),
        _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred")
    };
}

/// <summary>Adds <c>correlationId</c> and <c>traceId</c> to every ProblemDetails body produced by the service (including framework generated ones).</summary>
public static class ProblemDetailsCorrelation
{
    public static void Enrich(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        problem.Extensions["correlationId"] = CorrelationContext.Current
            ?? context.HttpContext.Items[CorrelationContext.HeaderName]?.ToString();
        problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
    }
}
