using Session.Cqrs.Domain;
using Session.Cqrs.Infrastructure;
using Session.Cqrs.Storage;

namespace Session.Cqrs.Application;

// ============================================================================= COMMANDS (write side)

public sealed record PlaceOrderCommand(string Customer, IReadOnlyList<OrderLine> Lines) : ICommand<Guid>;

public sealed record CancelOrderCommand(Guid OrderId, string? Reason) : ICommand<int>;

public sealed class PlaceOrderHandler(OrderWriteStore store, EventBus bus) : ICommandHandler<PlaceOrderCommand, Guid>
{
    public Task<Guid> Handle(PlaceOrderCommand command, CancellationToken cancellationToken)
    {
        var (order, placed) = Order.Place(command.Customer, command.Lines);   // 1. domain decides (invariants)
        store.Add(order);                                                     // 2. persist the write model
        bus.Publish(placed);                                                  // 3. announce what happened
        return Task.FromResult(order.Id);                                     // commands return an id, not data
    }
}

public sealed class CancelOrderHandler(OrderWriteStore store, EventBus bus) : ICommandHandler<CancelOrderCommand, int>
{
    public Task<int> Handle(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var order = store.Get(command.OrderId) ?? throw new NotFoundException($"Order {command.OrderId} does not exist.");

        OrderCancelled cancelled;
        lock (order)   // one writer at a time per aggregate (a real system would use optimistic concurrency / a DB)
        {
            cancelled = order.Cancel(command.Reason ?? "");
        }

        bus.Publish(cancelled);
        return Task.FromResult(order.Version);
    }
}

// ============================================================================= QUERIES (read side)

public sealed record GetOrderQuery(Guid OrderId) : IQuery<OrderSummary?>;

public sealed record ListOrdersQuery(OrderStatus? Status, string? Customer) : IQuery<IReadOnlyList<OrderSummary>>;

/// <summary>Queries never touch the write model: they read the denormalised projection only.</summary>
public sealed class GetOrderHandler(OrderReadStore readStore) : IQueryHandler<GetOrderQuery, OrderSummary?>
{
    public Task<OrderSummary?> Handle(GetOrderQuery query, CancellationToken cancellationToken) =>
        Task.FromResult(readStore.Get(query.OrderId));
}

public sealed class ListOrdersHandler(OrderReadStore readStore) : IQueryHandler<ListOrdersQuery, IReadOnlyList<OrderSummary>>
{
    public Task<IReadOnlyList<OrderSummary>> Handle(ListOrdersQuery query, CancellationToken cancellationToken)
    {
        var result = readStore.All()
            .Where(o => query.Status is null || o.Status == query.Status.ToString())
            .Where(o => string.IsNullOrWhiteSpace(query.Customer) || o.Customer.Contains(query.Customer, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(o => o.PlacedAt)
            .ToList();

        return Task.FromResult<IReadOnlyList<OrderSummary>>(result);
    }
}
