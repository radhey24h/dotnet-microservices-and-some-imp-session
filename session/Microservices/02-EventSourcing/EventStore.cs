namespace Session.EventSourcing;

public sealed record StoredEvent(string StreamId, int Version, long GlobalPosition, DateTimeOffset At, AccountEvent Data);

public sealed class ConcurrencyException(string streamId, int expected, int actual)
    : Exception($"Stream '{streamId}' is at version {actual}, but the writer expected {expected}.")
{
    public int Expected { get; } = expected;
    public int Actual { get; } = actual;
}

/// <summary>
/// An append-only log of events per stream (think EventStoreDB, Marten or a SQL table
/// <c>Events(StreamId, Version, Type, Payload)</c> with a unique index on (StreamId, Version)).
/// </summary>
public sealed class EventStore
{
    private readonly Dictionary<string, List<StoredEvent>> _streams = [];
    private readonly List<StoredEvent> _all = [];
    private readonly object _gate = new();

    /// <summary>
    /// Appends events if - and only if - the stream is still at <paramref name="expectedVersion"/>.
    /// This one comparison is optimistic concurrency: no locks are held while the user "thinks".
    /// </summary>
    public int Append(string streamId, int expectedVersion, IEnumerable<AccountEvent> events)
    {
        lock (_gate)
        {
            if (!_streams.TryGetValue(streamId, out var stream))
            {
                _streams[streamId] = stream = [];
            }

            if (stream.Count != expectedVersion)
            {
                throw new ConcurrencyException(streamId, expectedVersion, stream.Count);
            }

            foreach (var data in events)
            {
                var stored = new StoredEvent(streamId, stream.Count + 1, _all.Count + 1, DateTimeOffset.UtcNow, data);
                stream.Add(stored);
                _all.Add(stored);
            }

            return stream.Count;
        }
    }

    public IReadOnlyList<StoredEvent> Load(string streamId, int? upToVersion = null)
    {
        lock (_gate)
        {
            if (!_streams.TryGetValue(streamId, out var stream))
            {
                return [];
            }

            return stream.Where(e => upToVersion is null || e.Version <= upToVersion).ToList();
        }
    }

    /// <summary>Every event of every stream in the order it was written (what a projection subscribes to).</summary>
    public IReadOnlyList<StoredEvent> ReadAll()
    {
        lock (_gate)
        {
            return _all.ToList();
        }
    }
}

public sealed class AccountRepository(EventStore store, int snapshotEvery = 0)
{
    private readonly Dictionary<string, Snapshot> _snapshots = [];

    public Account Load(string accountId, int? upToVersion = null)
    {
        var snapshot = upToVersion is null ? _snapshots.GetValueOrDefault(accountId) : null;
        var history = store.Load(accountId, upToVersion);
        return history.Count == 0 ? throw new KeyNotFoundException($"No such account: {accountId}") : Account.Rehydrate(history, snapshot);
    }

    public void Save(Account account)
    {
        if (account.Uncommitted.Count == 0)
        {
            return;
        }

        store.Append(account.Id, account.ExpectedVersion, account.Uncommitted);   // may throw ConcurrencyException
        account.MarkCommitted();

        if (snapshotEvery > 0 && account.Version - (_snapshots.GetValueOrDefault(account.Id)?.Version ?? 0) >= snapshotEvery)
        {
            _snapshots[account.Id] = account.ToSnapshot();
        }
    }
}
