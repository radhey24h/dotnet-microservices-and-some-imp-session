using Session.EventSourcing;
using Session.Shared;

return await Demo.RunAsync("Event Sourcing - state as a sequence of facts", args,
    new Scenario("basics", "Events are the data; state is a replay", Scenarios.Basics),
    new Scenario("concurrency", "Optimistic concurrency on a stream", Scenarios.OptimisticConcurrency),
    new Scenario("timetravel", "Time travel, audit and corrections", Scenarios.TimeTravelAndAudit),
    new Scenario("snapshots", "Snapshots and rebuilding projections", Scenarios.SnapshotsAndProjections),
    new Scenario("versioning", "Event versioning with upcasters", Scenarios.EventVersioning));
