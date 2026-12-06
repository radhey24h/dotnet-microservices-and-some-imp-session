namespace Session.EventSourcing;

// ------------------------------------------------------------------------------------------------
// In event sourcing the events ARE the data. The current state is just a left-fold over them.
// Events are past tense, immutable facts: you never update or delete them, you append a new one.
// ------------------------------------------------------------------------------------------------

public abstract record AccountEvent(string AccountId);

public sealed record AccountOpened(string AccountId, string Owner) : AccountEvent(AccountId);

public sealed record MoneyDeposited(string AccountId, decimal Amount) : AccountEvent(AccountId);

public sealed record MoneyWithdrawn(string AccountId, decimal Amount) : AccountEvent(AccountId);

public sealed record AccountClosed(string AccountId) : AccountEvent(AccountId);

public sealed class InsufficientFundsException(string message) : Exception(message);

/// <summary>An aggregate rebuilt from its events. Behaviour methods decide, <see cref="Apply"/> only mutates.</summary>
public sealed class Account
{
    private readonly List<AccountEvent> _uncommitted = [];

    public string Id { get; private set; } = "";
    public string Owner { get; private set; } = "";
    public decimal Balance { get; private set; }
    public bool IsClosed { get; private set; }

    /// <summary>Number of events applied so far (= version of the stream this state corresponds to).</summary>
    public int Version { get; private set; }

    /// <summary>How many events had to be replayed to build this instance (shows the benefit of snapshots).</summary>
    public int ReplayedEvents { get; private set; }

    public IReadOnlyList<AccountEvent> Uncommitted => _uncommitted;

    public int ExpectedVersion => Version - _uncommitted.Count;

    // ------------------------------------------------------------------ commands (decide -> raise events)

    public static Account Open(string id, string owner)
    {
        var account = new Account();
        account.Raise(new AccountOpened(id, owner));
        return account;
    }

    public void Deposit(decimal amount)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Deposit must be positive.");
        if (IsClosed) throw new InvalidOperationException("The account is closed.");
        Raise(new MoneyDeposited(Id, amount));
    }

    public void Withdraw(decimal amount)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Withdrawal must be positive.");
        if (IsClosed) throw new InvalidOperationException("The account is closed.");
        if (amount > Balance) throw new InsufficientFundsException($"Balance {Balance} is not enough for {amount}.");
        Raise(new MoneyWithdrawn(Id, amount));
    }

    public void Close()
    {
        if (Balance != 0) throw new InvalidOperationException("Withdraw the remaining balance first.");
        Raise(new AccountClosed(Id));
    }

    // ------------------------------------------------------------------ state changes (no decisions here!)

    private void Raise(AccountEvent @event)
    {
        Apply(@event);
        _uncommitted.Add(@event);
    }

    public void Apply(AccountEvent @event)
    {
        switch (@event)
        {
            case AccountOpened e: Id = e.AccountId; Owner = e.Owner; break;
            case MoneyDeposited e: Balance += e.Amount; break;
            case MoneyWithdrawn e: Balance -= e.Amount; break;
            case AccountClosed: IsClosed = true; break;
        }

        Version++;
    }

    public void MarkCommitted() => _uncommitted.Clear();

    // ------------------------------------------------------------------ rebuilding

    public static Account Rehydrate(IEnumerable<StoredEvent> history, Snapshot? snapshot = null)
    {
        var account = new Account();
        if (snapshot is not null)
        {
            account.Id = snapshot.AccountId;
            account.Owner = snapshot.Owner;
            account.Balance = snapshot.Balance;
            account.IsClosed = snapshot.IsClosed;
            account.Version = snapshot.Version;
        }

        foreach (var stored in history.Where(h => h.Version > account.Version))
        {
            account.Apply(stored.Data);    // <-- put a breakpoint here: this loop IS event sourcing
            account.ReplayedEvents++;
        }

        return account;
    }

    public Snapshot ToSnapshot() => new(Id, Owner, Balance, IsClosed, Version);
}

/// <summary>A cached copy of the state at a version, only an optimisation to avoid replaying a long history.</summary>
public sealed record Snapshot(string AccountId, string Owner, decimal Balance, bool IsClosed, int Version);
