using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Common.Logging;

/// <summary>Logs every outgoing HTTP call (method, url, status and duration) so a request can be followed across services.</summary>
public sealed class LoggingDelegatingHandler(ILogger<LoggingDelegatingHandler> logger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        logger.LogInformation("Calling {Method} {Url}", request.Method, request.RequestUri);

        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            var elapsed = stopwatch.Elapsed.TotalMilliseconds;

            if (response.IsSuccessStatusCode)
            {
                logger.LogInformation("{Method} {Url} returned {StatusCode} in {Elapsed:0.0} ms",
                    request.Method, request.RequestUri, (int)response.StatusCode, elapsed);
            }
            else
            {
                logger.LogWarning("{Method} {Url} returned non-success {StatusCode} in {Elapsed:0.0} ms",
                    request.Method, request.RequestUri, (int)response.StatusCode, elapsed);
            }

            return response;
        }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            var uri = request.RequestUri;
            var host = uri is null ? "unknown" : uri.IsDefaultPort ? uri.DnsSafeHost : $"{uri.DnsSafeHost}:{uri.Port}";

            logger.LogCritical(ex, "Unable to connect to {Host}; check that the service is running and its URL is configured correctly", host);

            return new HttpResponseMessage(HttpStatusCode.BadGateway) { RequestMessage = request };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "{Method} {Url} failed after {Elapsed:0.0} ms", request.Method, request.RequestUri, stopwatch.Elapsed.TotalMilliseconds);
            throw;
        }
    }
}
