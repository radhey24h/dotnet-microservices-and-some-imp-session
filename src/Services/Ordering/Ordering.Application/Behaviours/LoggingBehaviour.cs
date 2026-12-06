using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Ordering.Application.Behaviours;

/// <summary>
/// Logs the start, duration and failure of every command/query. Only the request <em>type</em> is logged,
/// never its payload, because commands carry payment card data.
/// </summary>
public class LoggingBehaviour<TRequest, TResponse>(ILogger<LoggingBehaviour<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        var stopwatch = Stopwatch.StartNew();
        logger.LogInformation("Handling {RequestName}", requestName);

        try
        {
            var response = await next(cancellationToken);
            logger.LogInformation("Handled {RequestName} in {Elapsed:0.0} ms", requestName, stopwatch.Elapsed.TotalMilliseconds);
            return response;
        }
        catch (Exception ex)
        {
            logger.LogWarning("{RequestName} failed after {Elapsed:0.0} ms with {ExceptionType}",
                requestName, stopwatch.Elapsed.TotalMilliseconds, ex.GetType().Name);
            throw;
        }
    }
}
