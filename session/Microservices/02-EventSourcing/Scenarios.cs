using System.Text.Json;
using System.Text.Json.Nodes;
using Session.Shared;

namespace Session.EventSourcing;

public static class Scenarios
{
    // =========================================================================================== 1
    public static Task Basics()
    {
        var store = new EventStore();
        var repository = new AccountRepository(store);

        Demo.Step("Open an account, deposit and withdraw - nothing is UPDATEd, three events are APPENDed");
        var account = Account.Open("ACC-1", "Asha");
        account.Deposit(100);
        account.Withdraw(30);
        repository.Save(account);
        PrintStream(store, "ACC-1");

        Demo.Step("The state is not stored anywhere: it is rebuilt by replaying the events");
        var rebuilt = repository.Load("ACC-1");
        Demo.Info($"Rehydrated: owner={rebuilt.Owner} balance={rebuilt.Balance} version={rebuilt.Version} (replayed {rebuilt.ReplayedEvents} events)");

        Demo.Step("A business rule rejects the command -> NO event is written");
        try
        {
            rebuilt.Withdraw(500);
        }
        catch (InsufficientFundsException ex)
        {
            Demo.Warn($"Rejected: {ex.Message}");
        }

        Demo.Info($"Events still in the stream: {store.Load("ACC-1").Count}");
        Demo.Lesson("Commands decide and raise events. Only events change state - and only events are stored.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 2
    public static Task OptimisticConcurrency()
    {
        var store = new EventStore();
        var repository = new AccountRepository(store);

        var seed = Account.Open("ACC-2", "Ben");
        seed.Deposit(100);
        repository.Save(seed);

        Demo.Step("Two people load the same account (balance 100, version 2) and each withdraws 80");
        var alice = repository.Load("ACC-2");
        var bob = repository.Load("ACC-2");
        alice.Withdraw(80);
        bob.Withdraw(80);                          // both saw 100, both think 80 is fine

        repository.Save(alice);
        Demo.Good("Alice saved first (version 3).");

        try
        {
            repository.Save(bob);                  // <-- breakpoint: expected 2, actual 3
        }
        catch (ConcurrencyException ex)
        {
            Demo.Warn($"Bob's save was refused: {ex.Message}");
        }

        Demo.Step("Bob retries: reload (now balance 20) and run the command again");
        var bobAgain = repository.Load("ACC-2");
        try
        {
            bobAgain.Withdraw(80);
        }
        catch (InsufficientFundsException ex)
        {
            Demo.Warn($"This time the business rule says no: {ex.Message}");
        }

        PrintStream(store, "ACC-2");
        Demo.Lesson("Optimistic concurrency = 'append only if the stream is still at the version I read'. No locks, no lost updates.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 3
    public static Task TimeTravelAndAudit()
    {
        var store = new EventStore();
        var repository = new AccountRepository(store);

        var account = Account.Open("ACC-3", "Chen");
        account.Deposit(50);
        account.Deposit(25);
        account.Withdraw(70);
        account.Deposit(10);
        repository.Save(account);

        Demo.Step("Time travel: the balance after each version");
        for (var version = 1; version <= account.Version; version++)
        {
            var past = repository.Load("ACC-3", version);
            Demo.Info($"  version {version}: balance {past.Balance,6}   <- {store.Load("ACC-3", version)[^1].Data.GetType().Name}");
        }

        Demo.Step("Mistakes are corrected with a NEW event, never by editing history");
        var current = repository.Load("ACC-3");
        current.Withdraw(5);   // e.g. a manual correction of a wrongly credited amount
        repository.Save(current);
        PrintStream(store, "ACC-3");

        Demo.Lesson("You get a free, complete audit log and can answer 'what did we know at 10:42?'. The price: history is forever (plan for GDPR: crypto-shredding).");
        return Task.CompletedTask;
    }

    // =========================================================================================== 4
    public static Task SnapshotsAndProjections()
    {
        const int total = 5250;

        Demo.Step($"Write a long history: {total} events on one account");
        var store = new EventStore();
        var plain = new AccountRepository(store);                     // no snapshots
        var withSnapshots = new AccountRepository(store, snapshotEvery: 1000);

        var account = Account.Open("ACC-4", "Dana");
        withSnapshots.Save(account);
        for (var batch = 0; batch < total / 250; batch++)
        {
            var current = withSnapshots.Load("ACC-4");
            for (var i = 0; i < 250 - (batch == 0 ? 1 : 0); i++)
            {
                current.Deposit(1);
            }

            withSnapshots.Save(current);
        }

        Demo.Step("Loading the aggregate: full replay vs snapshot + tail");
        var full = plain.Load("ACC-4");
        var fast = withSnapshots.Load("ACC-4");
        Demo.Info($"  without snapshot: replayed {full.ReplayedEvents,5} events -> balance {full.Balance}");
        Demo.Info($"  with snapshot   : replayed {fast.ReplayedEvents,5} events -> balance {fast.Balance}  (same state)");

        Demo.Step("Projections: a read model is just another fold over the events - rebuildable at any time");
        var other = Account.Open("ACC-5", "Eli");
        other.Deposit(40);
        other.Withdraw(15);
        plain.Save(other);

        var report = new DepositReport();
        foreach (var stored in store.ReadAll())
        {
            report.Apply(stored.Data);
        }

        foreach (var (owner, line) in report.Lines.OrderByDescending(l => l.Value.Deposited))
        {
            Demo.Info($"  {owner,-6} deposited {line.Deposited,6}  withdrawn {line.Withdrawn,4}  ({line.Events} events)");
        }

        Demo.Lesson("A brand-new report (this one did not exist when the events were written) is built by replaying history. Snapshots only speed up loading a single aggregate.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 5
    public static Task EventVersioning()
    {
        Demo.Step("Events live forever, so their shape must evolve. The old payloads stay as they were written:");
        string[] stored =
        [
            """{"type":"MoneyDeposited","v":1,"accountId":"ACC-9","amount":10}""",
            """{"type":"MoneyDeposited","v":2,"accountId":"ACC-9","amount":25,"currency":"USD"}""",
        ];
        foreach (var json in stored)
        {
            Demo.Info($"  stored: {json}");
        }

        Demo.Step("An UPCASTER converts old versions to the current one while reading (the store is never rewritten)");
        foreach (var json in stored)
        {
            var current = Upcast(JsonNode.Parse(json)!.AsObject());
            Demo.Info($"  read  : {current.ToJsonString(new JsonSerializerOptions())}");
        }

        Demo.Lesson("Prefer additive changes + upcasters over rewriting history. Never change the meaning of an existing event type; introduce MoneyDepositedV3 instead.");
        return Task.CompletedTask;
    }

    private static JsonObject Upcast(JsonObject json)
    {
        if (json["v"]!.GetValue<int>() == 1)
        {
            json["currency"] = "EUR";   // v1 predates multi-currency: the business agreed all old money is EUR
            json["v"] = 2;
        }

        return json;
    }

    // ------------------------------------------------------------------------------------------- helpers
    private static void PrintStream(EventStore store, string streamId)
    {
        Demo.Info($"  stream {streamId}:");
        foreach (var e in store.Load(streamId))
        {
            Demo.Info($"    v{e.Version,-2} {e.Data}");
        }
    }

    private sealed class DepositReport
    {
        private readonly Dictionary<string, string> _ownerByAccount = [];

        public Dictionary<string, (decimal Deposited, decimal Withdrawn, int Events)> Lines { get; } = [];

        public void Apply(AccountEvent @event)
        {
            switch (@event)
            {
                case AccountOpened e:
                    _ownerByAccount[e.AccountId] = e.Owner;
                    Lines[e.Owner] = (0, 0, 1);
                    break;
                case MoneyDeposited e:
                    Update(e.AccountId, l => l with { Deposited = l.Deposited + e.Amount });
                    break;
                case MoneyWithdrawn e:
                    Update(e.AccountId, l => l with { Withdrawn = l.Withdrawn + e.Amount });
                    break;
            }
        }

        private void Update(string accountId, Func<(decimal Deposited, decimal Withdrawn, int Events), (decimal Deposited, decimal Withdrawn, int Events)> change)
        {
            var owner = _ownerByAccount[accountId];
            var line = change(Lines[owner]);
            Lines[owner] = line with { Events = line.Events + 1 };
        }
    }
}
