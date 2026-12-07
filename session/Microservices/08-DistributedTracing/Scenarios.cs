using System.Diagnostics;
using Session.Shared;

namespace Session.DistributedTracing;

public static class Scenarios
{
    // =========================================================================================== 1
    public static async Task OneTraceAcrossServices()
    {
        using var collector = new Collector();
        await new CheckoutFlow(new FlowOptions()).CheckoutAsync("swn");

        collector.PrintAndClear();
        Demo.Lesson("Same trace id in every log. Slow Catalog call (KB-2) stands out in the tree.");
    }

    // =========================================================================================== 2
    public static async Task WithoutPropagation()
    {
        using var collector = new Collector();
        await new CheckoutFlow(new FlowOptions(Propagate: false)).CheckoutAsync("swn");

        var traces = collector.TraceCount;
        collector.PrintAndClear();
        Demo.Bad($"  {traces} unrelated traces for ONE user request. Look at the log lines above: every service printed a different trace id.");
        Demo.Lesson("If one hop forgets the trace header, logs no longer connect. Most common tracing bug.");
    }

    // =========================================================================================== 3
    public static async Task FindTheFailure()
    {
        using var collector = new Collector();
        var status = await new CheckoutFlow(new FlowOptions(FailOrdering: true)).CheckoutAsync("swn");

        Demo.Warn($"  the client received HTTP {status}. All it knows is 'something failed'.");
        collector.PrintAndClear();
        Demo.Lesson("From the gateway error log, follow the trace — ERR starts at INSERT orders.");
    }

    // =========================================================================================== 4
    public static async Task BaggageDemo()
    {
        Demo.Step("Baggage ON: 'tenant' set once at the gateway arrives in the Catalog service");
        using (var collector = new Collector())
        {
            await new CheckoutFlow(new FlowOptions(Baggage: true)).CheckoutAsync("swn");
            collector.PrintAndClear();
        }

        Demo.Step("Baggage OFF: only the trace id travels");
        using (var collector = new Collector())
        {
            await new CheckoutFlow(new FlowOptions(Baggage: false)).CheckoutAsync("swn");
            collector.PrintAndClear();
        }

        Demo.Lesson("Baggage carries small context (tenant) to every hop. Keep it tiny; no secrets.");
    }

    // =========================================================================================== 5
    public static async Task MessagingPropagation()
    {
        using var collector = new Collector();
        await using var broker = new InMemoryBroker(new BrokerOptions { Latency = TimeSpan.FromMilliseconds(40) });

        // Consumer 1: child of the producer span (one trace). Consumer 2: new trace + LINK back to the producer.
        broker.Subscribe("order.placed", "email", async envelope =>
        {
            var parent = Propagation.Parse(envelope.CorrelationId);                      // traceparent travels in the message header
            var span = Telemetry.Notification.StartActivity("order.placed process (email)", ActivityKind.Consumer, parent);
            await Telemetry.InSpan(span, async () =>
            {
                TraceLog.Write("email", "sending confirmation e-mail");
                await Task.Delay(25);
                return 0;
            });
        });

        broker.Subscribe("order.placed", "analytics", async envelope =>
        {
            var producer = Propagation.Parse(envelope.CorrelationId);
            var span = Telemetry.Notification.StartActivity("order.placed process (analytics)", ActivityKind.Consumer,
                parentContext: default, tags: null, links: [new ActivityLink(producer)]);
            await Telemetry.InSpan(span, async () =>
            {
                TraceLog.Write("analytics", "updating statistics");
                await Task.Delay(10);
                return 0;
            });
        });

        using (var publish = Telemetry.Ordering.StartActivity("order.placed publish", ActivityKind.Producer))
        {
            TraceLog.Write("ordering", "publishing order.placed");
            await broker.PublishAsync(Envelope.Create("order.placed", new { OrderId = "ORD-1" }, correlationId: publish!.Id));   // <-- traceparent in the message
        }

        await broker.DrainAsync();
        collector.PrintAndClear();
        Demo.Lesson("Put the trace id on the message. Child span or link — both connect producer and consumer.");
    }
}
