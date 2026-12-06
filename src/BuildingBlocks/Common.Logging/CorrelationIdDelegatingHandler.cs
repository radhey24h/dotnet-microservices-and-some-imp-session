namespace Common.Logging;

/// <summary>
/// Propagates the ambient correlation id on every outgoing HttpClient call.
/// Also used for gRPC clients created with <c>AddGrpcClient</c> because they run on top of HttpClient.
/// </summary>
public sealed class CorrelationIdDelegatingHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Headers.Contains(CorrelationContext.HeaderName))
        {
            request.Headers.TryAddWithoutValidation(
                CorrelationContext.HeaderName,
                CorrelationContext.Current ?? CorrelationContext.NewId());
        }

        return base.SendAsync(request, cancellationToken);
    }
}
