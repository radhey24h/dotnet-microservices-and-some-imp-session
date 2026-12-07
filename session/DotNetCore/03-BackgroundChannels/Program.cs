using Session.BackgroundChannels;
using Session.Shared;

return await Demo.RunAsync("Background jobs — email / outbox without blocking checkout", args,
    new Scenario("backpressure", "Fast producer, slow worker — queue grows or waits", Scenarios.Backpressure),
    new Scenario("consumers", "More workers = faster for I/O jobs", Scenarios.ParallelConsumers),
    new Scenario("shutdown", "Deploy kills the pod — finish current job cleanly", Scenarios.GracefulShutdown),
    new Scenario("crash", "One bad job must not take down the API", Scenarios.WorkerCrashes),
    new Scenario("periodic", "Timer that overlaps itself vs PeriodicTimer", Scenarios.PeriodicWork));
