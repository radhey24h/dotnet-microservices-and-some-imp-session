using Session.BackgroundChannels;
using Session.Shared;

return await Demo.RunAsync(".NET background work - Channel<T>, BackgroundService, shutdown, timers", args,
    new Scenario("backpressure", "Channel<T>: unbounded vs bounded (backpressure) vs drop", Scenarios.Backpressure),
    new Scenario("consumers", "Several consumers on one channel", Scenarios.ParallelConsumers),
    new Scenario("shutdown", "Graceful shutdown of a BackgroundService", Scenarios.GracefulShutdown),
    new Scenario("crash", "What happens when ExecuteAsync throws", Scenarios.WorkerCrashes),
    new Scenario("periodic", "Timer vs PeriodicTimer (overlapping runs)", Scenarios.PeriodicWork));
