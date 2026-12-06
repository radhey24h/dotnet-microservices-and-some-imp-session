using Session.Shared;

namespace Session.SagaOrchestration;

public sealed class OutOfStockException(string sku) : Exception($"Not enough stock for '{sku}'");

public sealed class PaymentDeclinedException(decimal amount) : Exception($"Payment of {amount:0.00} was declined");

public sealed class ShippingUnavailableException() : Exception("No carrier available for this address");

// The three participants. Each owns its own data (database-per-service) and exposes a command plus its compensation.
// IMPORTANT: every operation is IDEMPOTENT (keyed by orderId). The orchestrator may repeat a command after a crash or
// a timeout, and a repeated command must not charge twice / reserve twice.

public sealed class InventoryService
{
    private readonly Dictionary<string, int> _stock = new() { ["KB-1"] = 10, ["OUT-OF-STOCK"] = 0 };
    private readonly Dictionary<string, (string Sku, int Qty)> _reservations = new();

    public int Stock(string sku) => _stock[sku];

    public Task ReserveAsync(string orderId, string sku, int quantity)
    {
        if (_reservations.ContainsKey(orderId))
        {
            Demo.Log("inventory", $"reserve {orderId}: already reserved (idempotent replay)");
            return Task.CompletedTask;
        }

        if (!_stock.TryGetValue(sku, out var available) || available < quantity)
        {
            throw new OutOfStockException(sku);
        }

        _stock[sku] = available - quantity;
        _reservations[orderId] = (sku, quantity);
        Demo.Log("inventory", $"reserved {quantity} x {sku} for {orderId} (left: {_stock[sku]})");
        return Task.CompletedTask;
    }

    public Task ReleaseAsync(string orderId)
    {
        if (_reservations.Remove(orderId, out var reservation))
        {
            _stock[reservation.Sku] += reservation.Qty;
            Demo.Log("inventory", $"RELEASED {reservation.Qty} x {reservation.Sku} for {orderId} (left: {_stock[reservation.Sku]})");
        }

        return Task.CompletedTask;
    }
}

public sealed class PaymentService
{
    private readonly Dictionary<string, decimal> _charges = new();

    public decimal DeclineAbove { get; set; } = 1_000m;

    /// <summary>Failure injection: the next N refund attempts fail (the payment provider is flaky).</summary>
    public int RefundFailuresRemaining { get; set; }

    public int ChargeCalls { get; private set; }

    public int ActiveCharges => _charges.Count;

    public Task ChargeAsync(string orderId, decimal amount)
    {
        ChargeCalls++;
        if (_charges.ContainsKey(orderId))
        {
            Demo.Log("payment", $"charge {orderId}: already charged (idempotent replay, customer NOT charged twice)");
            return Task.CompletedTask;
        }

        if (amount > DeclineAbove)
        {
            throw new PaymentDeclinedException(amount);
        }

        _charges[orderId] = amount;
        Demo.Log("payment", $"charged {amount:0.00} for {orderId}");
        return Task.CompletedTask;
    }

    public Task RefundAsync(string orderId)
    {
        if (RefundFailuresRemaining > 0)
        {
            RefundFailuresRemaining--;
            throw new TimeoutException("payment provider timed out");
        }

        if (_charges.Remove(orderId, out var amount))
        {
            Demo.Log("payment", $"REFUNDED {amount:0.00} for {orderId}");
        }

        return Task.CompletedTask;
    }
}

public sealed class ShippingService
{
    private readonly HashSet<string> _shipments = [];

    public bool NoCarrierAvailable { get; set; }

    public int ActiveShipments => _shipments.Count;

    public Task ScheduleAsync(string orderId)
    {
        if (NoCarrierAvailable)
        {
            throw new ShippingUnavailableException();
        }

        if (_shipments.Add(orderId))
        {
            Demo.Log("shipping", $"shipment scheduled for {orderId}");
        }

        return Task.CompletedTask;
    }

    public Task CancelAsync(string orderId)
    {
        if (_shipments.Remove(orderId))
        {
            Demo.Log("shipping", $"CANCELLED shipment for {orderId}");
        }

        return Task.CompletedTask;
    }
}
