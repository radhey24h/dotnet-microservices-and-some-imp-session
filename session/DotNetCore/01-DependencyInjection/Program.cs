using Session.DependencyInjection;
using Session.Shared;

return await Demo.RunAsync("DI lifetimes — the DbContext-in-a-singleton bug", args,
    new Scenario("lifetimes", "Transient vs Scoped vs Singleton (per request)", Scenarios.Lifetimes),
    new Scenario("captive", "Singleton keeps a DbContext — then the fix", Scenarios.CaptiveDependency),
    new Scenario("disposal", "Who disposes what", Scenarios.Disposal),
    new Scenario("keyed", "Stripe vs PayPal as keyed services", Scenarios.KeyedAndMultiple),
    new Scenario("decorator", "Add logging around OrderService", Scenarios.DecoratorAndGenerics));
