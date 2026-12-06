using Session.Shared;

namespace Session.OutboxInbox;

public static class Scenarios
{
    private sealed class World(bool useInbox, BrokerOptions? options = null) : IAsyncDisposable
    {
        public InMemoryBroker Broker { get; } = new(options);
        public OrderService Orders { get; private set; } = null!;
        public ShippingService Shipping { get; private set; } = null!;

        public World Start()
        {
            Orders = new OrderService(Broker);
            Shipping = new ShippingService(Broker, useInbox);
            return this;
        }

        public void Print(string label = "state") =>
            Demo.Info($"  {label}: orders={Orders.Orders}  outbox pending={Orders.PendingOutbox}  shipments={Shipping.Shipments} " +
                      $"(distinct orders shipped: {Shipping.DistinctOrdersShipped})");

        public async ValueTask DisposeAsync()
        {
            await Broker.DisposeAsync();
            Orders.Dispose();
            Shipping.Dispose();
        }
    }

    // =========================================================================================== 1
    public static async Task DualWriteProblem()
    {
        Demo.Step("A) commit the order, then publish; the process dies in between");
        await using (var world = new World(useInbox: false).Start())
        {
            try
            {
                await world.Orders.PlaceNaiveCommitThenPublishAsync(new OrderPlaced("ORD-1", 100m), crashBetween: true);
            }
            catch (SimulatedCrashException ex)
            {
                Demo.Bad($"  *** {ex.Message} ***");
            }

            await world.Broker.DrainAsync();
            world.Print();
            Demo.Bad("  The order exists but Shipping will NEVER hear about it. Nothing retries it. Silent data inconsistency.");
        }

        Demo.Step("B) publish first, then commit; the database rejects the order (CHECK Amount > 0)");
        await using (var world = new World(useInbox: false).Start())
        {
            try
            {
                await world.Orders.PlaceNaivePublishThenCommitAsync(new OrderPlaced("ORD-2", -5m));
            }
            catch (Exception ex)
            {
                Demo.Bad($"  *** DB error: {ex.Message.Split('.')[0]} ***");
            }

            await world.Broker.DrainAsync();
            world.Print();
            Demo.Bad("  A shipment exists for an order that was never saved. A 'ghost event'.");
        }

        Demo.Lesson("You cannot make a DB commit and a broker publish atomic (two systems, no shared transaction). Swapping the order of the two writes only changes the failure mode.");
    }

    // =========================================================================================== 2
    public static async Task OutboxFixesIt()
    {
        await using var world = new World(useInbox: false).Start();

        Demo.Step("1. Business row + outbox row in ONE transaction; the message is NOT sent yet");
        world.Orders.PlaceWithOutbox(new OrderPlaced("ORD-1", 100m));
        world.Print("after commit");

        Demo.Step("2. A failure before COMMIT rolls back BOTH rows: no order and no phantom message");
        try
        {
            world.Orders.PlaceWithOutbox(new OrderPlaced("ORD-2", 50m), failBeforeCommit: true);
        }
        catch (InvalidOperationException ex)
        {
            Demo.Warn($"  {ex.Message}");
        }

        world.Print("after failed attempt");
        Demo.Info("  (numbers unchanged: ORD-2 left no order row and no outbox row)");

        Demo.Step("3. The process was down for a while. When the relay runs, the pending message is published");
        await world.Orders.FlushOutboxAsync();
        await world.Broker.DrainAsync();
        world.Print("after relay");

        Demo.Lesson("The outbox turns the dual write into ONE local transaction + a retryable publish. State change and 'intent to publish' now succeed or fail together. The event can be late, never lost.");
    }

    // =========================================================================================== 3
    public static async Task RelayDuplicates()
    {
        Demo.Step("The relay publishes, then crashes BEFORE marking the row as sent. After restart it publishes again.");

        foreach (var useInbox in new[] { false, true })
        {
            Demo.Step(useInbox ? "Consumer WITH inbox" : "Consumer WITHOUT inbox");
            await using var world = new World(useInbox).Start();
            world.Orders.PlaceWithOutbox(new OrderPlaced("ORD-1", 100m));

            try
            {
                await world.Orders.FlushOutboxAsync(crashAfterPublishingNth: n => n == 1);
            }
            catch (SimulatedCrashException ex)
            {
                Demo.Bad($"  *** relay: {ex.Message} ***");
            }

            Demo.Info("  relay restarts and sees the row still unsent ...");
            await world.Orders.FlushOutboxAsync();
            await world.Broker.DrainAsync();

            world.Print();
            if (useInbox)
            {
                Demo.Good("  one order -> one shipment");
            }
            else
            {
                Demo.Bad("  one order -> TWO shipments");
            }
        }

        Demo.Lesson("Outbox gives AT-LEAST-ONCE delivery, never exactly-once. The relay uses the SAME MessageId on every attempt so the consumer can recognise a repeat.");
    }

    // =========================================================================================== 4
    public static async Task InboxIdempotency()
    {
        await using var world = new World(useInbox: true).Start();

        Demo.Step("1. The handler fails AFTER creating the shipment but BEFORE commit; the broker redelivers");
        world.Shipping.FailuresRemaining = 1;
        world.Orders.PlaceWithOutbox(new OrderPlaced("ORD-1", 100m));
        await world.Orders.FlushOutboxAsync();
        await world.Broker.DrainAsync();
        world.Print();
        Demo.Good("  rollback removed BOTH the shipment and the inbox row, so the retry processed it properly (exactly one shipment)");

        Demo.Step("2. The very same message arrives again (broker duplicate)");
        var duplicate = Envelope.Create(Topics.OrderPlaced, new OrderPlaced("ORD-2", 20m), "dup", messageId: Guid.NewGuid());
        await world.Broker.PublishAsync(duplicate);
        await world.Broker.PublishAsync(duplicate);     // same MessageId twice
        await world.Broker.DrainAsync();
        world.Print();
        Demo.Good("  ORD-2 was delivered twice but shipped once: 2 shipments in total (ORD-1, ORD-2), not 3");

        Demo.Lesson("INBOX = 'INSERT MessageId' in the same transaction as the business effect. The primary key makes the check race-free, the shared transaction makes it crash-safe. Never check-then-act in two steps.");
    }

    // =========================================================================================== 5
    public static async Task EndToEnd()
    {
        Demo.Step("10 orders; the broker duplicates ~50% of messages; the relay crashes once mid-way");
        await using var world = new World(useInbox: true, new BrokerOptions { DuplicateRate = 0.5, Seed = 7, Latency = TimeSpan.FromMilliseconds(5) }).Start();

        for (var i = 1; i <= 10; i++)
        {
            world.Orders.PlaceWithOutbox(new OrderPlaced($"ORD-{i:00}", 10m * i));
        }

        world.Print("before relay");

        var crashedOnce = false;
        for (var round = 1; world.Orders.PendingOutbox > 0; round++)
        {
            try
            {
                await world.Orders.FlushOutboxAsync(n =>
                {
                    if (!crashedOnce && n == 4)
                    {
                        crashedOnce = true;
                        return true;
                    }

                    return false;
                });
            }
            catch (SimulatedCrashException ex)
            {
                Demo.Bad($"  *** relay round {round}: {ex.Message} -> supervisor restarts it ***");
            }
        }

        await world.Broker.DrainAsync();
        world.Print("final");

        var ok = world.Orders.Orders == 10 && world.Shipping.Shipments == 10 && world.Shipping.DistinctOrdersShipped == 10;
        if (ok)
        {
            Demo.Good("  exactly 10 shipments despite duplicates and a relay crash");
        }
        else
        {
            Demo.Bad("  mismatch!");
        }

        Demo.Lesson("'Exactly-once processing' = at-least-once delivery (outbox + retries) + idempotent consumer (inbox). That combination, not a magic broker setting, is what real systems use.");
    }
}
