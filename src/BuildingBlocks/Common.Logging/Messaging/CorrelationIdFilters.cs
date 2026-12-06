using MassTransit;
using Microsoft.Extensions.Logging;

namespace Common.Logging.Messaging;

/// <summary>Copies the ambient correlation id onto every published message as the <c>X-Correlation-ID</c> header.</summary>
public sealed class CorrelationIdPublishFilter<T> : IFilter<PublishContext<T>> where T : class
{
    public Task Send(PublishContext<T> context, IPipe<PublishContext<T>> next)
    {
        context.Headers.Set(CorrelationContext.HeaderName, CorrelationContext.Current ?? CorrelationContext.NewId());
        return next.Send(context);
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlationIdPublish");
}

/// <summary>
/// Restores the correlation id from the message header while a consumer runs, so every log line written by the
/// consumer (and by anything it calls) carries the id of the HTTP request that produced the message.
/// </summary>
public sealed class CorrelationIdConsumeFilter<T>(ILogger<CorrelationIdConsumeFilter<T>> logger) : IFilter<ConsumeContext<T>>
    where T : class
{
    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        var headerValue = context.Headers.Get<string>(CorrelationContext.HeaderName);
        var correlationId = CorrelationContext.IsValid(headerValue)
            ? headerValue
            : context.CorrelationId?.ToString("N");

        using (CorrelationContext.Begin(correlationId))
        {
            logger.LogInformation("Consuming {MessageType} (MessageId {MessageId}, attempt {Attempt})",
                typeof(T).Name, context.MessageId, context.GetRetryAttempt() + 1);

            try
            {
                await next.Send(context);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Consumer failed for {MessageType} (MessageId {MessageId})", typeof(T).Name, context.MessageId);
                throw;
            }
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlationIdConsume");
}

public static class MassTransitCorrelationExtensions
{
    /// <summary>Registers the publish and consume filters that carry the correlation id through the message broker.</summary>
    public static void UseCorrelationId(this IBusFactoryConfigurator configurator, IRegistrationContext context)
    {
        configurator.UsePublishFilter(typeof(CorrelationIdPublishFilter<>), context);
        configurator.UseConsumeFilter(typeof(CorrelationIdConsumeFilter<>), context);
    }
}
