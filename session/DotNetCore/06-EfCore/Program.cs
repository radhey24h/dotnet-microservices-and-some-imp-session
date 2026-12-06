using Session.EfCore;
using Session.Shared;

return await Demo.RunAsync("EF Core - N+1, tracking, concurrency, bulk operations, transactions", args,
    new Scenario("n+1", "The N+1 query problem (counted, not guessed)", Scenarios.NPlusOne),
    new Scenario("tracking", "Change tracking vs AsNoTracking", Scenarios.Tracking),
    new Scenario("concurrency", "Lost updates and optimistic concurrency", Scenarios.Concurrency),
    new Scenario("bulk", "ExecuteUpdate / ExecuteDelete", Scenarios.BulkOperations),
    new Scenario("transactions", "SaveChanges atomicity and explicit transactions", Scenarios.Transactions));
