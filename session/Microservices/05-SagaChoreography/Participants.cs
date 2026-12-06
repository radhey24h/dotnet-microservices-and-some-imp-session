using Session.Shared;

namespace Session.SagaChoreography;

/// <summary>One event shape for all topics keeps the demo short; the TOPIC says what happened.</summary>
public sealed record OrderEvent(string OrderId, string Sku, int Quantity, decimal Amount, string? Reason = null);

public static class Topics
{
    public const string OrderPlaced = "order.placed";
    public const string InventoryReserved = "inventory.reserved";
    public const string InventoryRejected = "inventory.rejected";
    public const string InventoryReleased = "inventory.released";
    public const string PaymentSucceeded = "payment.succeeded";
    public const string PaymentFailed = "payment.failed";
    public const string PaymentRefunded = "payment.refunded";
    public const string ShipmentScheduled = "shipment.scheduled";
    public const string ShipmentFailed = "shipment.failed";
}

/// <summary>Records who published what, so we can print the "invisible" flow at the end.</summary>
public sealed class EventTrace
{
    private readonly List<(string Service, string Topic)> _events = [];

    public void Add(string service, string topic) { lock (_events) _events.Add((service, topic)); }

    public void Print()
    {
        Demo.Info("  event trace (this is the saga; no single class contains it):");
        lock (_events)
        {
            foreach (var (service, topic) in _events)
            {
                Demo.Info($"    {service,-10} --> {topic}");
            }
        }
    }
}

/// <summary>
/// Base class for a choreography participant. It subscribes to the events it cares about and publishes new events.
/// It has NO idea who else exists; it only knows event names.
/// </summary>
public abstract class Participant(string name, InMemoryBroker broker, EventTrace trace)
{
    private readonly HashSet<Guid> _processed = [];

    /// <summary>Turn off to see what happens with duplicate deliveries when the consumer is NOT idempotent.</summary>
    public bool Deduplicate { get; set; } = true;

    protected string Name => name;

    protected void On(string topic, Func<OrderEvent, Task> handler) =>
        broker.Subscribe(topic, name, async envelope =>
        {
            if (Deduplicate && _processed.Contains(envelope.MessageId))
            {
                Demo.Log(name, $"duplicate {topic} ignored (MessageId already processed)");
                return;
            }

            Demo.Log(name, $"<= {topic}");
            await handler(envelope.Read<OrderEvent>());                 // <-- breakpoint: a participant reacting to an event

            // Mark as processed only AFTER success, otherwise a retry of a failed handler would be skipped as a "duplicate".
            _processed.Add(envelope.MessageId);
        });

    protected Task Emit(string topic, OrderEvent evt)
    {
        trace.Add(name, topic);
        Demo.Log(name, $"=> {topic}");
        return broker.PublishAsync(topic, evt, correlationId: evt.OrderId);
    }
}

public sealed class OrderService : Participant
{
    private readonly Dictionary<string, string> _status = new();

    public OrderService(InMemoryBroker broker, EventTrace trace) : base("order", broker, trace)
    {
        On(Topics.ShipmentScheduled, e => Set(e.OrderId, "CONFIRMED"));
        On(Topics.InventoryRejected, e => Set(e.OrderId, $"CANCELLED ({e.Reason})"));
        On(Topics.InventoryReleased, e => Set(e.OrderId, $"CANCELLED ({e.Reason})"));
    }

    public string StatusOf(string orderId) => _status.GetValueOrDefault(orderId, "unknown");

    public Task PlaceAsync(OrderEvent order)
    {
        _status[order.OrderId] = "PENDING";
        return Emit(Topics.OrderPlaced, order);
    }

    private Task Set(string orderId, string status)
    {
        _status[orderId] = status;
        Demo.Log(Name, $"order {orderId} is now {status}");
        return Task.CompletedTask;
    }
}

public sealed class InventoryService : Participant
{
    private readonly Dictionary<string, int> _reserved = new();

    public InventoryService(InMemoryBroker broker, EventTrace trace) : base("inventory", broker, trace)
    {
        On(Topics.OrderPlaced, Reserve);
        On(Topics.PaymentFailed, Release);       // compensation, triggered by somebody else's failure event
        On(Topics.PaymentRefunded, Release);     // compensation, one hop later in the chain
    }

    public int Stock { get; private set; } = 10;

    public int Reservations => _reserved.Count;

    private Task Reserve(OrderEvent e)
    {
        if (e.Sku == "OUT-OF-STOCK" || e.Quantity > Stock)
        {
            return Emit(Topics.InventoryRejected, e with { Reason = "out of stock" });
        }

        Stock -= e.Quantity;
        _reserved[e.OrderId] = e.Quantity;
        return Emit(Topics.InventoryReserved, e);
    }

    private Task Release(OrderEvent e)
    {
        if (_reserved.Remove(e.OrderId, out var quantity))
        {
            Stock += quantity;
            Demo.Log(Name, $"released {quantity} for {e.OrderId} (stock {Stock})");
        }

        return Emit(Topics.InventoryReleased, e);
    }
}

public sealed class PaymentService : Participant
{
    private readonly List<decimal> _charges = [];

    public PaymentService(InMemoryBroker broker, EventTrace trace) : base("payment", broker, trace)
    {
        On(Topics.InventoryReserved, Charge);
        On(Topics.ShipmentFailed, Refund);       // compensation
    }

    public decimal DeclineAbove { get; set; } = 1_000m;

    /// <summary>Failure injection: the handler throws every time (a bug, a poison message).</summary>
    public bool Broken { get; set; }

    /// <summary>Number of times money was actually taken (should be 1 per order).</summary>
    public int Charges => _charges.Count;

    private Task Charge(OrderEvent e)
    {
        if (Broken)
        {
            throw new InvalidOperationException("payment handler crashed (NullReference in production, probably)");
        }

        if (e.Amount > DeclineAbove)
        {
            return Emit(Topics.PaymentFailed, e with { Reason = "payment declined" });
        }

        _charges.Add(e.Amount);
        Demo.Log(Name, $"charged {e.Amount:0.00} (total charges so far: {_charges.Count})");
        return Emit(Topics.PaymentSucceeded, e);
    }

    private Task Refund(OrderEvent e)
    {
        if (_charges.Count > 0)
        {
            _charges.RemoveAt(_charges.Count - 1);
            Demo.Log(Name, $"refunded {e.Amount:0.00}");
        }

        return Emit(Topics.PaymentRefunded, e);
    }
}

public sealed class ShippingService : Participant
{
    public ShippingService(InMemoryBroker broker, EventTrace trace) : base("shipping", broker, trace) =>
        On(Topics.PaymentSucceeded, Schedule);

    public bool NoCarrierAvailable { get; set; }

    private Task Schedule(OrderEvent e) =>
        NoCarrierAvailable
            ? Emit(Topics.ShipmentFailed, e with { Reason = "no carrier available" })
            : Emit(Topics.ShipmentScheduled, e);
}
