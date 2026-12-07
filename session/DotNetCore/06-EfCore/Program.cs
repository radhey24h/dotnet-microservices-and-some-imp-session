using Session.EfCore;
using Session.Shared;

return await Demo.RunAsync("EF Core — order list and stock in a shop DB", args,
    new Scenario("n+1", "Order list fires 11 SQL queries — then the fix", Scenarios.NPlusOne),
    new Scenario("tracking", "When EF tracks entities (and when it should not)", Scenarios.Tracking),
    new Scenario("concurrency", "Two buyers, one product — lost update", Scenarios.Concurrency),
    new Scenario("bulk", "Raise all prices in one SQL", Scenarios.BulkOperations),
    new Scenario("transactions", "Order saved but stock not reduced", Scenarios.Transactions));
