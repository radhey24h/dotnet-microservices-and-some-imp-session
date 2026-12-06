using Session.Shared;

namespace Session.SagaChoreography;

public static class Scenarios
{
    private sealed class World : IAsyncDisposable
    {
        public InMemoryBroker Broker { get; }
        public EventTrace Trace { get; } = new();
        public OrderService Orders { get; }
        public InventoryService Inventory { get; }
        public PaymentService Payment { get; }
        public ShippingService Shipping { get; }

        public World(BrokerOptions? options = null)
        {
            Broker = new InMemoryBroker(options);
            Orders = new OrderService(Broker, Trace);
            Inventory = new InventoryService(Broker, Trace);
            Payment = new PaymentService(Broker, Trace);
            Shipping = new ShippingService(Broker, Trace);
        }

        public async Task PlaceAndWaitAsync(OrderEvent order)
        {
            await Orders.PlaceAsync(order);
            await Broker.DrainAsync();
        }

        public void PrintSummary(string orderId)
        {
            Trace.Print();
            Demo.Info($"  order {orderId}: {Orders.StatusOf(orderId)}   | stock={Inventory.Stock}  reservations={Inventory.Reservations}  charges={Payment.Charges}");
        }

        public ValueTask DisposeAsync() => Broker.DisposeAsync();
    }

    // =========================================================================================== 1
    public static async Task HappyPath()
    {
        await using var world = new World();
        await world.PlaceAndWaitAsync(new OrderEvent("ORD-1", "KB-1", 2, 99.90m));

        world.PrintSummary("ORD-1");
        Demo.Lesson("No orchestrator: Order publishes OrderPlaced, Inventory reacts, Payment reacts to THAT, Shipping reacts to THAT. The flow is the chain of subscriptions.");
    }

    // =========================================================================================== 2
    public static async Task PaymentDeclined()
    {
        await using var world = new World();
        await world.PlaceAndWaitAsync(new OrderEvent("ORD-2", "KB-1", 1, 5_000m));

        world.PrintSummary("ORD-2");
        Demo.Lesson("Failure is just another event (payment.failed). Whoever has something to undo subscribes to it (Inventory releases the stock) and announces the result (inventory.released) for Order.");
    }

    // =========================================================================================== 3
    public static async Task ShippingFails()
    {
        await using var world = new World();
        world.Shipping.NoCarrierAvailable = true;
        await world.PlaceAndWaitAsync(new OrderEvent("ORD-3", "KB-1", 3, 120m));

        world.PrintSummary("ORD-3");
        Demo.Lesson("The compensation WALKS BACK through events: shipment.failed -> payment refunds -> payment.refunded -> inventory releases -> inventory.released -> order cancelled. Nobody coordinated it, and nobody can see it in one place.");
    }

    // =========================================================================================== 4
    public static async Task DuplicateDeliveries()
    {
        var options = new BrokerOptions { DuplicateRate = 1.0 };   // brokers are at-least-once: EVERY message arrives twice

        Demo.Step("Consumers are NOT idempotent (deduplication off)");
        await using (var naive = new World(options))
        {
            naive.Payment.Deduplicate = false;
            naive.Inventory.Deduplicate = false;
            await naive.PlaceAndWaitAsync(new OrderEvent("ORD-4", "KB-1", 1, 49m));
            naive.Trace.Print();
            Demo.Bad($"  charges={naive.Payment.Charges} (expected 1), stock={naive.Inventory.Stock} (expected 9)");
        }

        Demo.Step("Consumers remember processed MessageIds (an INBOX)");
        await using (var safe = new World(options))
        {
            await safe.PlaceAndWaitAsync(new OrderEvent("ORD-4", "KB-1", 1, 49m));
            safe.Trace.Print();
            Demo.Good($"  charges={safe.Payment.Charges} (expected 1), stock={safe.Inventory.Stock} (expected 9)");
        }

        Demo.Lesson("Message brokers deliver AT LEAST once. In a choreography each duplicate fans out into more duplicates downstream. Every consumer must be idempotent (inbox, demo 06).");
    }

    // =========================================================================================== 5
    public static async Task StuckSaga()
    {
        await using var world = new World(new BrokerOptions { MaxDeliveryAttempts = 3 });
        world.Payment.Broken = true;
        await world.PlaceAndWaitAsync(new OrderEvent("ORD-5", "KB-1", 1, 49m));

        world.PrintSummary("ORD-5");
        Demo.Bad($"  dead letters: {world.Broker.DeadLetters.Count}   order status: {world.Orders.StatusOf("ORD-5")}   stock reserved but never released: {10 - world.Inventory.Stock}");
        Demo.Lesson("When a participant breaks, nobody 'owns' the saga: the order stays PENDING and the stock stays reserved. Choreography needs a watchdog (timeouts), dead-letter monitoring and distributed tracing (demo 08).");
    }
}
