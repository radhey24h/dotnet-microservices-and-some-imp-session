using Microsoft.Data.Sqlite;
using Session.Shared;

namespace Session.OutboxInbox;

public sealed record OrderPlaced(string OrderId, decimal Amount);

public sealed class SimulatedCrashException(string where) : Exception($"process crashed at '{where}'");

public static class Topics
{
    public const string OrderPlaced = "order.placed";
}

/// <summary>The PRODUCER. Owns the Orders table and the Outbox table in the same database.</summary>
public sealed class OrderService : IDisposable
{
    private const string Schema = """
        CREATE TABLE Orders (OrderId TEXT PRIMARY KEY, Amount REAL NOT NULL CHECK (Amount > 0));
        CREATE TABLE Outbox (
            MessageId TEXT PRIMARY KEY,      -- becomes the broker MessageId: stable across republishing, enables dedupe
            Topic     TEXT NOT NULL,
            Payload   TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            SentAt    TEXT NULL              -- NULL = still has to be published
        );
        """;

    private readonly InMemoryBroker _broker;

    public OrderService(InMemoryBroker broker)
    {
        _broker = broker;
        Db = new Database(Schema);
    }

    public Database Db { get; }

    public long Orders => Db.Count("SELECT COUNT(*) FROM Orders");

    public long PendingOutbox => Db.Count("SELECT COUNT(*) FROM Outbox WHERE SentAt IS NULL");

    // ------------------------------------------------------------------------------------------------------------
    // WRONG #1: commit, then publish.   Crash in between => order saved, event LOST.
    // ------------------------------------------------------------------------------------------------------------
    public async Task PlaceNaiveCommitThenPublishAsync(OrderPlaced order, bool crashBetween)
    {
        using (var connection = Db.Open())
        {
            Database.Execute(connection, "INSERT INTO Orders VALUES ($id, $amount)", null, ("$id", order.OrderId), ("$amount", order.Amount));
        }

        Demo.Log("order", $"order {order.OrderId} committed to the database");

        if (crashBetween)
        {
            throw new SimulatedCrashException("between DB commit and broker publish");   // <-- the dual-write gap
        }

        await _broker.PublishAsync(Topics.OrderPlaced, order, order.OrderId);
    }

    // ------------------------------------------------------------------------------------------------------------
    // WRONG #2: publish, then commit.   DB failure => event for an order that DOES NOT EXIST.
    // ------------------------------------------------------------------------------------------------------------
    public async Task PlaceNaivePublishThenCommitAsync(OrderPlaced order)
    {
        await _broker.PublishAsync(Topics.OrderPlaced, order, order.OrderId);
        Demo.Log("order", $"event for {order.OrderId} already published ...");

        using var connection = Db.Open();
        Database.Execute(connection, "INSERT INTO Orders VALUES ($id, $amount)", null, ("$id", order.OrderId), ("$amount", order.Amount));
    }

    // ------------------------------------------------------------------------------------------------------------
    // RIGHT: ONE local transaction writes the business row AND the outgoing message. A relay publishes it later.
    // ------------------------------------------------------------------------------------------------------------
    public void PlaceWithOutbox(OrderPlaced order, bool failBeforeCommit = false)
    {
        using var connection = Db.Open();
        using var transaction = connection.BeginTransaction();                 // <-- breakpoint: the atomic unit

        Database.Execute(connection, "INSERT INTO Orders VALUES ($id, $amount)", transaction,
            ("$id", order.OrderId), ("$amount", order.Amount));

        Database.Execute(connection, "INSERT INTO Outbox VALUES ($mid, $topic, $payload, $at, NULL)", transaction,
            ("$mid", Guid.NewGuid().ToString()),
            ("$topic", Topics.OrderPlaced),
            ("$payload", System.Text.Json.JsonSerializer.Serialize(order)),
            ("$at", DateTime.UtcNow.ToString("O")));

        if (failBeforeCommit)
        {
            throw new InvalidOperationException("something failed before COMMIT");   // disposing the transaction rolls BOTH rows back
        }

        transaction.Commit();
        Demo.Log("order", $"order {order.OrderId} + outbox message committed atomically");
    }

    /// <summary>
    /// The OUTBOX RELAY (a.k.a. message relay / publisher). Production options: a BackgroundService polling this table,
    /// or change-data-capture (Debezium) reading the DB log. Delivery guarantee: AT LEAST ONCE.
    /// </summary>
    public async Task<int> FlushOutboxAsync(Func<int, bool>? crashAfterPublishingNth = null)
    {
        var published = 0;
        using var connection = Db.Open();

        var pending = new List<(string MessageId, string Topic, string Payload)>();
        using (var select = connection.CreateCommand())
        {
            select.CommandText = "SELECT MessageId, Topic, Payload FROM Outbox WHERE SentAt IS NULL ORDER BY CreatedAt";
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                pending.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        foreach (var (messageId, topic, payload) in pending)
        {
            // Same MessageId on every attempt: a republished message is recognisable as a duplicate by the consumer.
            await _broker.PublishAsync(new Envelope(Guid.Parse(messageId), topic, payload, CorrelationId: messageId[..8]));
            published++;
            Demo.Log("relay", $"published {messageId[..8]}");

            if (crashAfterPublishingNth?.Invoke(published) == true)
            {
                throw new SimulatedCrashException("after publish, before marking the outbox row as sent");   // <-- classic duplicate source
            }

            Database.Execute(connection, "UPDATE Outbox SET SentAt = $at WHERE MessageId = $id", null,
                ("$at", DateTime.UtcNow.ToString("O")), ("$id", messageId));
        }

        return published;
    }

    public void Dispose() => Db.Dispose();
}

/// <summary>The CONSUMER. Owns Shipments and the Inbox table in the same database.</summary>
public sealed class ShippingService : IDisposable
{
    private const string Schema = """
        CREATE TABLE Shipments (Id INTEGER PRIMARY KEY AUTOINCREMENT, OrderId TEXT NOT NULL);
        CREATE TABLE Inbox (MessageId TEXT PRIMARY KEY, ProcessedAt TEXT NOT NULL);   -- the PRIMARY KEY is the dedupe mechanism
        """;

    public ShippingService(InMemoryBroker broker, bool useInbox)
    {
        Db = new Database(Schema);
        UseInbox = useInbox;
        broker.Subscribe(Topics.OrderPlaced, "shipping", HandleAsync);
    }

    public Database Db { get; }

    public bool UseInbox { get; set; }

    /// <summary>Failure injection: the next N messages fail AFTER the business effect, BEFORE commit.</summary>
    public int FailuresRemaining { get; set; }

    public long Shipments => Db.Count("SELECT COUNT(*) FROM Shipments");

    public long DistinctOrdersShipped => Db.Count("SELECT COUNT(DISTINCT OrderId) FROM Shipments");

    private Task HandleAsync(Envelope envelope)
    {
        var order = envelope.Read<OrderPlaced>();
        using var connection = Db.Open();
        using var transaction = connection.BeginTransaction();

        if (UseInbox)
        {
            try
            {
                // INBOX: record the MessageId in the SAME transaction as the business effect.
                Database.Execute(connection, "INSERT INTO Inbox VALUES ($mid, $at)", transaction,
                    ("$mid", envelope.MessageId.ToString()), ("$at", DateTime.UtcNow.ToString("O")));
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)       // UNIQUE / PRIMARY KEY violation = already processed
            {
                Demo.Log("shipping", $"duplicate message {envelope.MessageId.ToString()[..8]} for {order.OrderId}: skipped by inbox");
                return Task.CompletedTask;
            }
        }

        Database.Execute(connection, "INSERT INTO Shipments (OrderId) VALUES ($id)", transaction, ("$id", order.OrderId));   // <-- the business effect

        if (FailuresRemaining > 0)
        {
            FailuresRemaining--;
            throw new InvalidOperationException("shipping crashed before COMMIT");   // rollback undoes shipment AND inbox row
        }

        transaction.Commit();
        Demo.Log("shipping", $"shipment created for {order.OrderId} (message {envelope.MessageId.ToString()[..8]}, attempt {envelope.DeliveryAttempt})");
        return Task.CompletedTask;
    }

    public void Dispose() => Db.Dispose();
}
