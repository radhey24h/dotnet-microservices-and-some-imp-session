using Session.Cqrs.Infrastructure;

namespace Session.Cqrs.Domain;

public enum OrderStatus { Placed, Cancelled }

public sealed record OrderLine(string Sku, int Quantity, decimal UnitPrice);

// -------------------------------------------------------------------------- events (the bridge write -> read)

public abstract record DomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; } = DateTimeOffset.UtcNow;
}

public sealed record OrderPlaced(Guid OrderId, string Customer, IReadOnlyList<OrderLine> Lines, int Version) : DomainEvent;

public sealed record OrderCancelled(Guid OrderId, string Reason, int Version) : DomainEvent;

// -------------------------------------------------------------------------- the WRITE model

/// <summary>
/// Aggregate of the write side: normalised, protects invariants, knows nothing about how it is displayed.
/// Every state change returns the domain event that describes it.
/// </summary>
public sealed class Order
{
    private readonly List<OrderLine> _lines = [];

    private Order()
    {
    }

    public Guid Id { get; private set; }
    public string Customer { get; private set; } = "";
    public IReadOnlyList<OrderLine> Lines => _lines;
    public OrderStatus Status { get; private set; }
    public int Version { get; private set; }

    public static (Order Order, OrderPlaced Event) Place(string customer, IEnumerable<OrderLine> lines)
    {
        var list = lines.ToList();

        // invariants live HERE, not in the controller and not in the read model
        if (string.IsNullOrWhiteSpace(customer))
        {
            throw new DomainException("An order needs a customer.");
        }

        if (list.Count is 0 or > 10)
        {
            throw new DomainException("An order needs between 1 and 10 lines.");
        }

        if (list.Any(l => l.Quantity <= 0 || l.UnitPrice < 0))
        {
            throw new DomainException("Quantity must be positive and the price cannot be negative.");
        }

        var order = new Order { Id = Guid.NewGuid(), Customer = customer.Trim(), Status = OrderStatus.Placed, Version = 1 };
        order._lines.AddRange(list);
        return (order, new OrderPlaced(order.Id, order.Customer, order.Lines, order.Version));
    }

    public OrderCancelled Cancel(string reason)
    {
        if (Status == OrderStatus.Cancelled)
        {
            throw new DomainException("The order is already cancelled.");
        }

        Status = OrderStatus.Cancelled;
        Version++;
        return new OrderCancelled(Id, string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason, Version);
    }
}
