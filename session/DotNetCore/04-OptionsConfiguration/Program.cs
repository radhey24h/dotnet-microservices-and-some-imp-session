using Session.OptionsConfiguration;
using Session.Shared;

return await Demo.RunAsync("Config — Payment settings per environment", args,
    new Scenario("layering", "Who wins: json vs env vs command line?", Scenarios.Layering),
    new Scenario("reload", "Config file changed while app runs", Scenarios.ReloadAndLifetimes),
    new Scenario("validation", "Bad Payment URL — fail at startup", Scenarios.ValidationAtStartup),
    new Scenario("named", "Different URLs for Catalog and Basket", Scenarios.NamedAndPostConfigure));
