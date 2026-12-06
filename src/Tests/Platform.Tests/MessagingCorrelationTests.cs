using Common.Logging;
using Common.Logging.Messaging;
using EventBus.Messages.Events;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Tests;

public class MessagingCorrelationTests
{
    [Fact]
    public async Task Consumer_runs_inside_the_correlation_id_of_the_publisher()
    {
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<CorrelationProbe>()
            .AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<ProbeConsumer>();
                x.UsingInMemory((ctx, cfg) =>
                {
                    cfg.UseCorrelationId(ctx);
                    cfg.ConfigureEndpoints(ctx);
                });
            })
            .BuildServiceProvider(true);

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();

        using (CorrelationContext.Begin("checkout-flow-42"))
        {
            await harness.Bus.Publish(new BasketCheckoutEvent { UserName = "swn" });
        }

        Assert.True(await harness.Consumed.Any<BasketCheckoutEvent>());
        Assert.Equal("checkout-flow-42", provider.GetRequiredService<CorrelationProbe>().SeenInConsumer);
        // and the ambient value does not leak after the consumer finished
        Assert.Null(CorrelationContext.Current);
    }

    public sealed class CorrelationProbe
    {
        public string? SeenInConsumer { get; set; }
    }

    private sealed class ProbeConsumer(CorrelationProbe probe) : IConsumer<BasketCheckoutEvent>
    {
        public Task Consume(ConsumeContext<BasketCheckoutEvent> context)
        {
            probe.SeenInConsumer = CorrelationContext.Current;
            return Task.CompletedTask;
        }
    }
}
