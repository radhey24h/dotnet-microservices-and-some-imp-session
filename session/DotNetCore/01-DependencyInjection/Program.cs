using Session.DependencyInjection;
using Session.Shared;

return await Demo.RunAsync(".NET dependency injection - lifetimes, captive dependencies, disposal, keyed services", args,
    new Scenario("lifetimes", "Transient vs Scoped vs Singleton", Scenarios.Lifetimes),
    new Scenario("captive", "Captive dependency: the classic DbContext bug", Scenarios.CaptiveDependency),
    new Scenario("disposal", "Who disposes what", Scenarios.Disposal),
    new Scenario("keyed", "Keyed services and multiple registrations", Scenarios.KeyedAndMultiple),
    new Scenario("decorator", "Decorators and open generics", Scenarios.DecoratorAndGenerics));
