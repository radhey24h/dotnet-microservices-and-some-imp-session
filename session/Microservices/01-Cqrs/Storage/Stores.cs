using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Session.Cqrs.Domain;

namespace Session.Cqrs.Storage;

// =============================================================================== write store
/// <summary>Normalised aggregate storage (imagine SQL Server tables Orders + OrderLines).</summary>
public sealed class OrderWriteStore
{
    private readonly ConcurrentDictionary<Guid, Order> _orders = new();

    public void Add(Order order) => _orders[order.Id] = order;

    public Order? Get(Guid id) => _orders.GetValueOrDefault(id);
}

// =============================================================================== read store
/// <summary>A flat, query-friendly shape: no joins needed, exactly what the screen shows.</summary>
public sealed record OrderSummary(
    Guid Id, string Customer, int ItemCount, decimal Total, string Status, DateTimeOffset PlacedAt, int ProjectedVersion, string? CancelReason);

/// <summary>Imagine a different database here (Elasticsearch, MongoDB, Redis...). Optimised for reads only.</summary>
public sealed class OrderReadStore
{
    private readonly ConcurrentDictionary<Guid, OrderSummary> _summaries = new();

    public OrderSummary? Get(Guid id) => _summaries.GetValueOrDefault(id);

    public IEnumerable<OrderSummary> All() => _summaries.Values;

    public void Upsert(OrderSummary summary) => _summaries[summary.Id] = summary;
}

// =============================================================================== event bus + projection
public sealed class EventBus
{
    private readonly Channel<DomainEvent> _channel = Channel.CreateUnbounded<DomainEvent>();
    private int _pending;

    public int Pending => Volatile.Read(ref _pending);

    public void Publish(DomainEvent domainEvent)
    {
        Interlocked.Increment(ref _pending);
        _channel.Writer.TryWrite(domainEvent);
    }

    public ChannelReader<DomainEvent> Reader => _channel.Reader;

    public void MarkProcessed() => Interlocked.Decrement(ref _pending);
}

public sealed class ProjectionOptions
{
    /// <summary>Artificial delay before an event reaches the read model. This is the eventual-consistency window.</summary>
    public int LagMs { get; set; } = 1500;
}

public sealed class ProjectionStats
{
    private int _processed;

    public int Processed => Volatile.Read(ref _processed);

    public void Increment() => Interlocked.Increment(ref _processed);
}

/// <summary>
/// Keeps the read model up to date by applying domain events (a "projector" / "denormaliser").
/// Put a breakpoint in <see cref="Apply"/>, POST an order and watch the write side commit first and the read side later.
/// </summary>
public sealed class ProjectionWorker(
    EventBus bus, OrderReadStore readStore, ProjectionStats stats, IOptionsMonitor<ProjectionOptions> options, ILogger<ProjectionWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var domainEvent in bus.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await Task.Delay(options.CurrentValue.LagMs, stoppingToken);   // simulates a slow / remote read store
                Apply(domainEvent);
                stats.Increment();
            }
            finally
            {
                bus.MarkProcessed();
            }
        }
    }

    private void Apply(DomainEvent domainEvent)
    {
        switch (domainEvent)
        {
            case OrderPlaced placed:
                readStore.Upsert(new OrderSummary(
                    placed.OrderId, placed.Customer, placed.Lines.Sum(l => l.Quantity), placed.Lines.Sum(l => l.Quantity * l.UnitPrice),
                    nameof(OrderStatus.Placed), placed.OccurredAt, placed.Version, null));
                logger.LogInformation("PROJECTION OrderPlaced {OrderId} is now visible to queries", placed.OrderId);
                break;

            case OrderCancelled cancelled when readStore.Get(cancelled.OrderId) is { } existing:
                readStore.Upsert(existing with
                {
                    Status = nameof(OrderStatus.Cancelled), ProjectedVersion = cancelled.Version, CancelReason = cancelled.Reason,
                });
                logger.LogInformation("PROJECTION OrderCancelled {OrderId} is now visible to queries", cancelled.OrderId);
                break;
        }
    }
}
