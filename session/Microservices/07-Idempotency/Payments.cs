using System.Collections.Concurrent;

namespace Session.Idempotency;

/// <summary>Marker: the filter hashes these arguments to detect "same key, different request" misuse.</summary>
public interface IIdempotentRequest;

public sealed record ChargeRequest(string OrderId, decimal Amount) : IIdempotentRequest;

public sealed record Payment(Guid PaymentId, string OrderId, decimal Amount, DateTimeOffset ChargedAt);

public sealed class PaymentOptions
{
    /// <summary>Simulated slow payment provider. Long enough to fire a second request while the first is running.</summary>
    public int ProcessingMs { get; set; } = 1500;
}

/// <summary>The "real" side effect: moves money. Every call that reaches <see cref="ChargeAsync"/> charges the customer.</summary>
public sealed class PaymentProcessor(Microsoft.Extensions.Options.IOptions<PaymentOptions> options, ILogger<PaymentProcessor> logger)
{
    private readonly ConcurrentQueue<Payment> _payments = new();

    public IReadOnlyCollection<Payment> Payments => _payments.ToArray();

    public async Task<Payment> ChargeAsync(string orderId, decimal amount, CancellationToken ct)
    {
        await Task.Delay(options.Value.ProcessingMs, ct);                                // slow provider

        var payment = new Payment(Guid.NewGuid(), orderId, amount, DateTimeOffset.UtcNow);   // <-- breakpoint: money is taken here
        _payments.Enqueue(payment);
        logger.LogWarning("MONEY MOVED: {Amount} for order {OrderId} (payment {PaymentId})", amount, orderId, payment.PaymentId);
        return payment;
    }

    public void Reset() => _payments.Clear();
}
