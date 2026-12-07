using Session.EventSourcing;
using Session.Shared;

return await Demo.RunAsync("Wallet / ledger: store what happened, rebuild the balance", args,
    new Scenario("basics", "Deposit and withdraw — rejected withdraw writes nothing", Scenarios.Basics),
    new Scenario("concurrency", "Two withdrawals at once — only one should win", Scenarios.OptimisticConcurrency),
    new Scenario("timetravel", "Replay history — balance as of event #2", Scenarios.TimeTravelAndAudit),
    new Scenario("snapshots", "Don't replay 5000 events every login", Scenarios.SnapshotsAndProjections),
    new Scenario("versioning", "Old events still load after we change the shape", Scenarios.EventVersioning));
