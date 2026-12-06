using Microsoft.AspNetCore.Http;

namespace Common.Logging;

/// <summary>
/// Reads <c>X-Correlation-ID</c> from the incoming request (or creates one), makes it ambient for the
/// whole request, stamps it on the response and writes it back onto the request headers so that
/// reverse proxies (Ocelot) forward the very same id downstream.
/// gRPC calls are plain HTTP/2 requests, so this middleware covers gRPC servers as well.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[CorrelationContext.HeaderName].FirstOrDefault();
        var correlationId = CorrelationContext.IsValid(incoming) ? incoming! : CorrelationContext.NewId();

        context.Request.Headers[CorrelationContext.HeaderName] = correlationId;
        context.Items[CorrelationContext.HeaderName] = correlationId;
        context.Response.OnStarting(static state =>
        {
            var (ctx, id) = ((HttpContext, string))state;
            ctx.Response.Headers[CorrelationContext.HeaderName] = id;
            return Task.CompletedTask;
        }, (context, correlationId));

        using (CorrelationContext.Begin(correlationId))
        {
            await next(context);
        }
    }
}
