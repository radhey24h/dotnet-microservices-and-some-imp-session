using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace Session.Shared;

/// <summary>A message on the wire. <see cref="MessageId"/> is what an inbox uses to detect duplicates.</summary>
public sealed record Envelope(Guid MessageId, string Topic, string Payload, string? CorrelationId = null, int DeliveryAttempt = 1)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public T Read<T>() => JsonSerializer.Deserialize<T>(Payload, Json)!;

    public static Envelope Create<T>(string topic, T message, string? correlationId = null, Guid? messageId = null) =>
        new(messageId ?? Guid.NewGuid(), topic, JsonSerializer.Serialize(message, Json), correlationId);
}

public sealed record DeadLetter(Envelope Message, string Subscriber, string Error);

public sealed class BrokerOptions
{
    /// <summary>Probability (0..1) that a successfully handled message is delivered a second time (at-least-once delivery).</summary>
    public double DuplicateRate { get; set; }

    /// <summary>A handler that throws is retried this many times in total, then the message goes to <see cref="InMemoryBroker.DeadLetters"/>.</summary>
    public int MaxDeliveryAttempts { get; set; } = 3;

    /// <summary>Simulated network latency per delivery.</summary>
    public TimeSpan Latency { get; set; } = TimeSpan.FromMilliseconds(20);

    public int? Seed { get; set; }
}

/// <summary>
/// A very small publish/subscribe broker (think RabbitMQ topic + one queue per subscriber):
/// at-least-once delivery, optional duplicates, retries and a dead-letter list, ordered per subscriber.
/// </summary>
public sealed class InMemoryBroker : IAsyncDisposable
{
    private sealed record Subscription(string Topic, string Name, Func<Envelope, Task> Handler, Channel<Envelope> Queue);

    private readonly List<Subscription> _subscriptions = [];
    private readonly List<Task> _loops = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly Random _random;
    private int _pending;

    public InMemoryBroker(BrokerOptions? options = null)
    {
        Options = options ?? new BrokerOptions();
        _random = Options.Seed is { } seed ? new Random(seed) : new Random();
    }

    public BrokerOptions Options { get; }

    public ConcurrentQueue<DeadLetter> DeadLetters { get; } = new();

    public void Subscribe(string topic, string subscriber, Func<Envelope, Task> handler)
    {
        var subscription = new Subscription(topic, subscriber, handler, Channel.CreateUnbounded<Envelope>());
        _subscriptions.Add(subscription);
        _loops.Add(Task.Run(() => Loop(subscription)));
    }

    public Task PublishAsync(Envelope message)
    {
        foreach (var subscription in _subscriptions.Where(s => s.Topic == message.Topic))
        {
            Interlocked.Increment(ref _pending);
            subscription.Queue.Writer.TryWrite(message);
        }

        return Task.CompletedTask;
    }

    public Task PublishAsync<T>(string topic, T message, string? correlationId = null) =>
        PublishAsync(Envelope.Create(topic, message, correlationId));

    /// <summary>Waits until every queue is empty and no handler is running (including messages published by handlers).</summary>
    public async Task DrainAsync(TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        var quiet = 0;
        while (DateTime.UtcNow < deadline)
        {
            quiet = Volatile.Read(ref _pending) == 0 ? quiet + 1 : 0;
            if (quiet >= 3)
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("The broker did not become idle in time.");
    }

    private async Task Loop(Subscription subscription)
    {
        try
        {
            await foreach (var envelope in subscription.Queue.Reader.ReadAllAsync(_stop.Token))
            {
                try
                {
                    await Task.Delay(Options.Latency, _stop.Token);
                    var delivered = await DeliverAsync(subscription, envelope);

                    if (delivered && NextDouble() < Options.DuplicateRate)
                    {
                        await DeliverAsync(subscription, envelope with { DeliveryAttempt = 1 });
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _pending);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // disposing
        }
    }

    private async Task<bool> DeliverAsync(Subscription subscription, Envelope envelope)
    {
        for (var attempt = 1; attempt <= Options.MaxDeliveryAttempts; attempt++)
        {
            try
            {
                await subscription.Handler(envelope with { DeliveryAttempt = attempt });
                return true;
            }
            catch (Exception ex) when (attempt < Options.MaxDeliveryAttempts)
            {
                Demo.Warn($"   broker: '{subscription.Name}' failed attempt {attempt}/{Options.MaxDeliveryAttempts} ({ex.Message}) -> redelivering");
                await Task.Delay(Options.Latency);
            }
            catch (Exception ex)
            {
                Demo.Bad($"   broker: '{subscription.Name}' gave up on {envelope.Topic} {envelope.MessageId:N} -> dead-letter queue ({ex.Message})");
                DeadLetters.Enqueue(new DeadLetter(envelope, subscription.Name, ex.Message));
            }
        }

        return false;
    }

    private double NextDouble()
    {
        lock (_random)
        {
            return _random.NextDouble();
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Queue.Writer.TryComplete();
        }

        await _stop.CancelAsync();
        try
        {
            await Task.WhenAll(_loops);
        }
        catch (OperationCanceledException)
        {
        }

        _stop.Dispose();
    }
}
