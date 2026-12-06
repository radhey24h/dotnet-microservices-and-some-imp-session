using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace Common.Logging;

/// <summary>One-liners that give every service the same logging / correlation / error handling / health behaviour.</summary>
public static class ServiceDefaultsExtensions
{
    /// <summary>
    /// Registers Serilog, ProblemDetails (with correlation id), the global exception handler and the HTTP handlers
    /// used to propagate the correlation id. Register service specific <c>IExceptionHandler</c>s BEFORE calling this.
    /// </summary>
    public static WebApplicationBuilder AddServiceDefaults(this WebApplicationBuilder builder)
    {
        builder.Host.UseSerilog(SeriLogger.Configure);

        builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsCorrelation.Enrich);
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        builder.Services.AddTransient<CorrelationIdDelegatingHandler>();
        builder.Services.AddTransient<LoggingDelegatingHandler>();

        return builder;
    }

    /// <summary>Adds correlation propagation and outgoing request logging to a typed/named HttpClient or gRPC client.</summary>
    public static IHttpClientBuilder AddCorrelationAndLogging(this IHttpClientBuilder builder) => builder
        .AddHttpMessageHandler<CorrelationIdDelegatingHandler>()
        .AddHttpMessageHandler<LoggingDelegatingHandler>();

    /// <summary>
    /// Correlation id first (so everything below is tagged), then one structured log line per request,
    /// then the exception handler (so handled errors are logged with their final status code).
    /// </summary>
    public static WebApplication UseServiceDefaults(this WebApplication app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();

        app.UseSerilogRequestLogging(options =>
        {
            options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
            options.GetLevel = (ctx, _, ex) =>
                IsProbe(ctx.Request.Path) ? Serilog.Events.LogEventLevel.Verbose
                : ex is not null || ctx.Response.StatusCode >= 500 ? Serilog.Events.LogEventLevel.Error
                : ctx.Response.StatusCode >= 400 ? Serilog.Events.LogEventLevel.Warning
                : Serilog.Events.LogEventLevel.Information;
            options.EnrichDiagnosticContext = (diagnostic, ctx) =>
            {
                diagnostic.Set("RequestHost", ctx.Request.Host.Value);
                diagnostic.Set("RequestScheme", ctx.Request.Scheme);
                diagnostic.Set("UserAgent", ctx.Request.Headers.UserAgent.ToString());
                diagnostic.Set("ClientIp", ctx.Connection.RemoteIpAddress?.ToString());
            };
        });

        app.UseExceptionHandler();
        app.UseStatusCodePages();

        return app;
    }

    /// <summary>
    /// <c>/hc</c>: readiness (runs every registered check, returns 503 when unhealthy) – use for Kubernetes readiness and dashboards.
    /// <c>/live</c>: liveness (no dependencies are checked) – use for Kubernetes liveness.
    /// </summary>
    public static IEndpointRouteBuilder MapDefaultHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/hc", new HealthCheckOptions
        {
            Predicate = _ => true,
            ResponseWriter = HealthResponseWriter.WriteAsync
        });

        endpoints.MapHealthChecks("/live", new HealthCheckOptions
        {
            Predicate = _ => false
        });

        return endpoints;
    }

    private static bool IsProbe(PathString path) =>
        path.StartsWithSegments("/hc") || path.StartsWithSegments("/live");
}
